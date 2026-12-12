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
using MichiPey.Application.Payments;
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
    public const string RegisterRateLimit = "register";
    public const string RefreshRateLimit = "refresh";
    public const string ProfileRateLimit = "profile";

    /// <summary>Installation id the app generates once (a UUID kept in secure storage); identifies the phone at login.</summary>
    public const string DeviceIdHeader = "X-Device-Id";

    /// <summary>Model and system of the phone, for example "Samsung SM-A546E - Android 14" (optional, at most 100 printable ASCII characters).</summary>
    public const string DeviceNameHeader = "X-Device-Name";

    private static readonly TimeSpan SseKeepAlive = TimeSpan.FromSeconds(20);

    public static void MapMichiPeyEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(LoginRateLimit);
        auth.MapPost("/refresh", RefreshAsync).AllowAnonymous().RequireRateLimiting(RefreshRateLimit);
        auth.MapPost("/register", RegisterAsync).AllowAnonymous().RequireRateLimiting(RegisterRateLimit);
        auth.MapPost("/logout", LogoutAsync);
        auth.MapGet("/me", GetMeAsync);
        auth.MapPatch("/me", UpdateMeAsync).RequireRateLimiting(ProfileRateLimit).AddEndpointFilter(RequireAcceptedTerms);
        auth.MapPost("/me/terms", AcceptTermsAsync).RequireRateLimiting(ProfileRateLimit);

        // Everything below needs the terms accepted (decided 10-dec-2026): 403 TERMS_ACCEPTANCE_REQUIRED otherwise.
        var api = app.MapGroup("/api").WithTags("Bills").AddEndpointFilter(RequireAcceptedTerms);
        api.MapGet("/bank-accounts", async (IUnitOfWork uow, IBankAccountRepository accounts, CancellationToken ct) =>
        {
            await uow.BeginAsync(ct);
            var list = await accounts.ListAsync(ct);
            await uow.RollbackAsync(ct);
            return TypedResults.Ok(list);
        });
        api.MapPost("/bills", CreateBillAsync);
        api.MapGet("/bills", ListBillsAsync);
        api.MapGet("/bills/{billId:guid}", GetBillAsync);
        api.MapPost("/bills/{billId:guid}/participants/{participantId:guid}/qr", IssueQrAsync);
        api.MapPost("/bills/{billId:guid}/cancel", CancelBillAsync);
        api.MapPost("/bills/{billId:guid}/close", CloseBillAsync);
        api.MapGet("/payments/alerts", ListPaymentAlertsAsync);
        api.MapGet("/bills/{billId:guid}/events", StreamBill);

        app.MapPost("/webhooks/pey", ReceivePeyWebhookAsync).AllowAnonymous().WithTags("Webhooks");
    }

    private static async Task<Results<Ok<SessionTokens>, ProblemHttpResult>> LoginAsync(
        LoginRequest request, AuthService auth, HttpContext http, CancellationToken ct)
    {
        var device = DeviceInfo.From(http.Request.Headers[DeviceIdHeader].ToString(), http.Request.Headers[DeviceNameHeader].ToString(), ClientIp(http));
        var result = await auth.LoginAsync(request.Email, request.Password, device, ClientIp(http), ct);
        switch (result.Outcome)
        {
            case LoginOutcome.Succeeded:
                return TypedResults.Ok(result.Tokens!);
            case LoginOutcome.Locked:
                http.Response.Headers.RetryAfter = result.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                return Problem(StatusCodes.Status429TooManyRequests, DomainErrors.LoginTemporarilyLocked,
                    "Too many wrong passwords from this phone. Wait and try again.",
                    new Dictionary<string, object?> { ["retryAfterSeconds"] = result.RetryAfterSeconds });
            default:
                return Unauthorized("INVALID_CREDENTIALS", "E-mail or password is not correct.");
        }
    }

    /// <summary>
    /// Endpoint filter: only users who accepted the terms and privacy notice may go on. The flag is read from the
    /// database on every request, so accepting (or a future reset by an administrator) applies at once.
    /// </summary>
    private static async ValueTask<object?> RequireAcceptedTerms(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (http.User.Identity?.IsAuthenticated == true)
        {
            var accounts = http.RequestServices.GetRequiredService<StaffAccounts>();
            var accepted = await accounts.GetTermsAcceptedAsync(UserId(http.User), http.RequestAborted);
            if (accepted is null)
            {
                return TypedResults.Unauthorized();
            }

            if (accepted is false)
            {
                throw new DomainException(DomainErrors.TermsAcceptanceRequired, "Accept the terms and privacy notice to continue.");
            }
        }

        return await next(context);
    }

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> AcceptTermsAsync(
        AcceptTermsRequest request, StaffAccounts accounts, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
        await accounts.AcceptTermsAsync(UserId(user), request.Accepted, ClientIp(http), ct) is { } profile
            ? TypedResults.Ok(ToMe(profile))
            : TypedResults.Unauthorized();

    private static async Task<Results<Ok<SessionTokens>, ProblemHttpResult>> RefreshAsync(
        RefreshRequest request, AuthService auth, HttpContext http, CancellationToken ct)
    {
        var tokens = await auth.RefreshAsync(request.RefreshToken, ClientIp(http), ct);
        return tokens is null ? Unauthorized("INVALID_REFRESH_TOKEN", "The session expired. Log in again.") : TypedResults.Ok(tokens);
    }

    private static async Task<Created<MeResponse>> RegisterAsync(
        RegisterRequest request, StaffAccounts accounts, HttpContext http, CancellationToken ct)
    {
        var profile = await accounts.RegisterAsync(
            new RegisterStaffCommand(request.DisplayName, request.Email, request.Password, request.AcceptedTerms, ClientIp(http)), ct);
        return TypedResults.Created("/api/auth/me", ToMe(profile));
    }

    /// <summary>Reads the profile from the database, not from the token, so a changed name or e-mail shows at once.</summary>
    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> GetMeAsync(
        StaffAccounts accounts, ClaimsPrincipal user, CancellationToken ct) =>
        await accounts.GetProfileAsync(UserId(user), ct) is { } profile ? TypedResults.Ok(ToMe(profile)) : TypedResults.Unauthorized();

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> UpdateMeAsync(
        UpdateProfileRequest request, StaffAccounts accounts, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        if (request.DisplayName is null && request.Email is null)
        {
            throw new BadHttpRequestException("Send displayName, email or both.");
        }

        var profile = await accounts.UpdateProfileAsync(
            new UpdateProfileCommand(UserId(user), SessionId(user), request.DisplayName, request.Email, request.CurrentPassword, ClientIp(http)), ct);
        return profile is null ? TypedResults.Unauthorized() : TypedResults.Ok(ToMe(profile));
    }

    private static MeResponse ToMe(StaffProfile profile) => new(profile.Id, profile.DisplayName, profile.Email, profile.TermsAccepted);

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

    /// <summary>Open bills of the authenticated user, to resume charging after the app closes. Only <c>status=OPEN</c> exists.</summary>
    private static async Task<Ok<IReadOnlyList<BillSummary>>> ListBillsAsync(
        string? status, BillQueries queries, ClaimsPrincipal user, CancellationToken ct)
    {
        if (!string.Equals(status, "OPEN", StringComparison.OrdinalIgnoreCase))
        {
            throw new BadHttpRequestException("Only status=OPEN is supported.");
        }

        return TypedResults.Ok(await queries.ListOpenAsync(UserId(user), ct));
    }

    /// <summary>Another user's bill answers 404, the same as a bill that does not exist.</summary>
    private static async Task<Results<Ok<BillView>, NotFound>> GetBillAsync(
        Guid billId, BillQueries queries, ClaimsPrincipal user, CancellationToken ct) =>
        await queries.GetAsync(billId, UserId(user), ct) is { } view ? TypedResults.Ok(view) : TypedResults.NotFound();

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

    /// <summary>Ends a partially paid bill whose remaining people will not pay with CoDi.</summary>
    private static async Task<NoContent> CloseBillAsync(Guid billId, BillCommands commands, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        await commands.CloseAsync(billId, UserId(user), ClientIp(http), ct);
        return TypedResults.NoContent();
    }

    /// <summary>Recent payments of the user's bills that do not match: short, over, repeated, or after cancelling or closing.</summary>
    private static async Task<Ok<IReadOnlyList<PaymentAlert>>> ListPaymentAlertsAsync(
        PaymentAlertQueries queries, ClaimsPrincipal user, CancellationToken ct) => TypedResults.Ok(await queries.ListAsync(UserId(user), ct));

    /// <summary>
    /// SSE (D19): first a SNAPSHOT of the bill, then the bill again after every change, and a PING every
    /// 20 s. The stream ends after the bill is settled, cancelled or closed. A bill that does not exist or belongs to another
    /// user answers 404 before the stream opens.
    /// </summary>
    private static async Task<Results<ServerSentEventsResult<BillStreamMessage>, NotFound>> StreamBill(
        Guid billId, BillQueries queries, BillEventHub hub, IServiceScopeFactory scopes, ClaimsPrincipal user, CancellationToken ct)
    {
        var staffUserId = UserId(user);
        if (await queries.GetAsync(billId, staffUserId, ct) is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.ServerSentEvents(StreamAsync(billId, staffUserId, hub, scopes, ct));
    }

    private static async IAsyncEnumerable<SseItem<BillStreamMessage>> StreamAsync(
        Guid billId, Guid staffUserId, BillEventHub hub, IServiceScopeFactory scopes, [EnumeratorCancellation] CancellationToken ct)
    {
        using var subscription = hub.Subscribe(billId);
        var snapshot = await LoadAsync(billId, staffUserId, scopes, ct);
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

            snapshot = await LoadAsync(billId, staffUserId, scopes, ct) ?? snapshot;
            yield return new SseItem<BillStreamMessage>(new BillStreamMessage(change, snapshot), "bill");
        }
    }

    private static async Task<BillView?> LoadAsync(Guid billId, Guid staffUserId, IServiceScopeFactory scopes, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BillQueries>().GetAsync(billId, staffUserId, ct);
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

    /// <summary>Session (phone) of the access token; null for access tokens issued before the <c>sid</c> claim existed.</summary>
    private static Guid? SessionId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(JwtRegisteredClaimNames.Sid), out var id) ? id : null;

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
