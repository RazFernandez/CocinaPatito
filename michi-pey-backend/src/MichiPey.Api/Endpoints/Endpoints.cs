using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using MichiPey.Api.Contracts;
using MichiPey.Api.Realtime;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Auth;
using MichiPey.Application.Bills;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Webhooks;
using MichiPey.Domain.Bills;
using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;
using MichiPey.Infrastructure.Pey;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.JsonWebTokens;

namespace MichiPey.Api.Endpoints;

/// <summary>HTTP endpoints of the API (minimal APIs).</summary>
internal static partial class Endpoints
{
    /// <summary>Largest webhook body accepted.</summary>
    public const int MaxWebhookBytes = 64 * 1024;

    public const string LoginRateLimit = "login";

    private static readonly TimeSpan SseKeepAlive = TimeSpan.FromSeconds(20);

    public static void MapMichiPeyEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimit);
        auth.MapPost("/refresh", RefreshAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimit);
        auth.MapPost("/logout", LogoutAsync);
        auth.MapGet("/me", (ClaimsPrincipal user) => TypedResults.Ok(new MeResponse(UserId(user), user.FindFirstValue(JwtRegisteredClaimNames.Name) ?? string.Empty)));

        var api = app.MapGroup("/api").WithTags("Bills");
        api.MapGet("/bank-accounts", async (IUnitOfWork uow, IBankAccountRepository accounts, CancellationToken ct) =>
        {
            await uow.BeginAsync(ct);
            var list = await accounts.ListAsync(ct);
            await uow.RollbackAsync(ct);
            return TypedResults.Ok(list);
        });
        api.MapPost("/bills", CreateBillAsync);
        api.MapGet("/bills/{billId:guid}", GetBillAsync);
        api.MapPost("/bills/{billId:guid}/participants/{participantId:guid}/qr", IssueQrAsync);
        api.MapPost("/bills/{billId:guid}/cancel", CancelBillAsync);
        api.MapGet("/bills/{billId:guid}/events", StreamBill);

        app.MapPost("/webhooks/pey", ReceivePeyWebhookAsync).AllowAnonymous().WithTags("Webhooks");
    }

    private static async Task<Results<Ok<SessionTokens>, ProblemHttpResult>> LoginAsync(
        LoginRequest request, AuthService auth, HttpContext http, CancellationToken ct)
    {
        var tokens = await auth.LoginAsync(request.Email, request.Password, ClientIp(http), ct);
        return tokens is null ? Unauthorized("INVALID_CREDENTIALS", "E-mail or password is not correct.") : TypedResults.Ok(tokens);
    }

    private static async Task<Results<Ok<SessionTokens>, ProblemHttpResult>> RefreshAsync(
        RefreshRequest request, AuthService auth, HttpContext http, CancellationToken ct)
    {
        var tokens = await auth.RefreshAsync(request.RefreshToken, ClientIp(http), ct);
        return tokens is null ? Unauthorized("INVALID_REFRESH_TOKEN", "The session expired. Log in again.") : TypedResults.Ok(tokens);
    }

    private static async Task<NoContent> LogoutAsync(RefreshRequest request, AuthService auth, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        await auth.LogoutAsync(UserId(user), request.RefreshToken, ClientIp(http), ct);
        return TypedResults.NoContent();
    }

    private static async Task<Created<BillView>> CreateBillAsync(
        CreateBillRequest request, BillCommands commands, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        var method = request.SplitMethod?.Trim().ToUpperInvariant() switch
        {
            "EQUAL" => SplitMethod.Equal,
            "CUSTOM" => SplitMethod.Custom,
            _ => throw new DomainException(DomainErrors.InvalidSplitInput, "splitMethod must be EQUAL or CUSTOM."),
        };
        var view = await commands.CreateAsync(new CreateBillCommand(
            UserId(user), request.Title, request.TotalAmount, request.CurrencyCode, method,
            [.. (request.Participants ?? []).Select(p => new ParticipantDraft(p.Label, p.Amount))], request.BankAccountId, ClientIp(http)), ct);
        return TypedResults.Created($"/api/bills/{view.Id}", view);
    }

    private static async Task<Results<Ok<BillView>, NotFound>> GetBillAsync(Guid billId, BillQueries queries, CancellationToken ct) =>
        await queries.GetAsync(billId, ct) is { } view ? TypedResults.Ok(view) : TypedResults.NotFound();

    private static async Task<Results<Created<QrView>, ProblemHttpResult>> IssueQrAsync(
        Guid billId, Guid participantId, IssueQrHandler handler, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        var result = await handler.HandleAsync(new IssueQrCommand(UserId(user), billId, participantId, ClientIp(http)), ct);
        switch (result.Outcome)
        {
            case IssueQrOutcome.Issued:
                return TypedResults.Created($"/api/bills/{billId}", result.Qr!);
            case IssueQrOutcome.TooSoon:
                http.Response.Headers.RetryAfter = result.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                return Problem(StatusCodes.Status429TooManyRequests, DomainErrors.QrRequestedTooSoon,
                    $"Wait {result.RetryAfterSeconds} s before requesting a new QR for this person.",
                    new Dictionary<string, object?> { ["retryAfterSeconds"] = result.RetryAfterSeconds });
            default:
                return Problem(StatusCodes.Status409Conflict, DomainErrors.ParticipantAlreadyPaid, "This person already paid.");
        }
    }

    private static async Task<NoContent> CancelBillAsync(Guid billId, BillCommands commands, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        await commands.CancelAsync(billId, UserId(user), ClientIp(http), ct);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// SSE (D19): first a SNAPSHOT of the bill, then the bill again after every change, and a PING every
    /// 20 s. The stream ends after the bill is settled or cancelled.
    /// </summary>
    private static ServerSentEventsResult<BillStreamMessage> StreamBill(
        Guid billId, BillEventHub hub, IServiceScopeFactory scopes, CancellationToken ct) =>
        TypedResults.ServerSentEvents(StreamAsync(billId, hub, scopes, ct));

    private static async IAsyncEnumerable<SseItem<BillStreamMessage>> StreamAsync(
        Guid billId, BillEventHub hub, IServiceScopeFactory scopes, [EnumeratorCancellation] CancellationToken ct)
    {
        using var subscription = hub.Subscribe(billId);
        var snapshot = await LoadAsync(billId, scopes, ct);
        if (snapshot is null)
        {
            yield break;
        }

        yield return new SseItem<BillStreamMessage>(new BillStreamMessage("SNAPSHOT", snapshot), "bill");
        while (snapshot.Status == BillViewBuilder.ToWire(BillStatus.Open) && !ct.IsCancellationRequested)
        {
            using var keepAlive = CancellationTokenSource.CreateLinkedTokenSource(ct);
            keepAlive.CancelAfter(SseKeepAlive);
            string? change = null;
            try
            {
                change = (await subscription.Reader.ReadAsync(keepAlive.Token)).Change;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // No change in 20 s: keep-alive below.
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            if (change is null)
            {
                yield return new SseItem<BillStreamMessage>(new BillStreamMessage("PING", null), "ping");
                continue;
            }

            snapshot = await LoadAsync(billId, scopes, ct) ?? snapshot;
            yield return new SseItem<BillStreamMessage>(new BillStreamMessage(change, snapshot), "bill");
        }
    }

    private static async Task<BillView?> LoadAsync(Guid billId, IServiceScopeFactory scopes, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BillQueries>().GetAsync(billId, ct);
    }

    /// <summary>
    /// Pey webhook (flow 4.3): verify the Standard Webhooks signature over the raw body, store it in the
    /// inbox and answer 200 at once. Anything not verified gets 401 and is not stored.
    /// </summary>
    private static async Task<Results<Ok, ProblemHttpResult>> ReceivePeyWebhookAsync(
        HttpRequest request, StandardWebhookVerifier verifier, ReceiveWebhookHandler handler, TimeProvider clock, ILoggerFactory loggers,
        CancellationToken ct)
    {
        var logger = loggers.CreateLogger("MichiPey.Webhooks");
        if (request.ContentLength > MaxWebhookBytes)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", "Webhook body too large.");
        }

        var body = await ReadBodyAsync(request, ct);
        if (body is null)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", "Webhook body too large.");
        }

        var id = request.Headers["webhook-id"].ToString();
        var timestamp = request.Headers["webhook-timestamp"].ToString();
        var verification = verifier.Verify(id, timestamp, request.Headers["webhook-signature"].ToString(), body, clock.GetUtcNow());
        if (verification != WebhookVerification.Valid)
        {
            LogRejected(logger, verification.ToString());
            return Problem(StatusCodes.Status401Unauthorized, "INVALID_SIGNATURE", "Webhook signature not valid.");
        }

        var isNew = await handler.HandleAsync(
            new VerifiedWebhook(id, DateTimeOffset.FromUnixTimeSeconds(long.Parse(timestamp, CultureInfo.InvariantCulture)), body), ct);
        LogAccepted(logger, id, isNew);
        return TypedResults.Ok();
    }

    private static async Task<string?> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxWebhookBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static Guid UserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id)
            ? id
            : throw new UnauthorizedAccessException("The access token has no valid subject.");

    private static string? ClientIp(HttpContext http) => http.Connection.RemoteIpAddress?.ToString();

    private static ProblemHttpResult Unauthorized(string code, string title) => Problem(StatusCodes.Status401Unauthorized, code, title);

    private static ProblemHttpResult Problem(int status, string code, string title, IDictionary<string, object?>? extensions = null)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Type = $"https://michipey.dev/errors/{code.ToLowerInvariant()}" };
        problem.Extensions["code"] = code;
        foreach (var (key, value) in extensions ?? new Dictionary<string, object?>())
        {
            problem.Extensions[key] = value;
        }

        return TypedResults.Problem(problem);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pey webhook rejected: {Reason}")]
    private static partial void LogRejected(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pey webhook {MessageId} accepted (new: {IsNew})")]
    private static partial void LogAccepted(ILogger logger, string messageId, bool isNew);
}
