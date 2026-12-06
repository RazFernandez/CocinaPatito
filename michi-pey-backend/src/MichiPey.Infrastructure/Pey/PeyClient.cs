using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MichiPey.Application.Abstractions;
using MichiPey.Domain.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MichiPey.Infrastructure.Pey;

/// <summary>
/// HTTP adapter for Pey (typed <see cref="HttpClient"/> from IHttpClientFactory). The API key is added per
/// request and never logged. QR creation is never retried automatically (it is not idempotent); queries
/// are retried once on transient failures.
/// </summary>
internal sealed partial class PeyClient(HttpClient http, IOptions<PeyOptions> options, ILogger<PeyClient> logger) : IPeyClient
{
    private const int MaxPages = 10;

    public async Task<PeyCreatedQr> CreateCodiQrAsync(PeyCreateQrRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = new PeyCreateQrBody(request.Amount, request.Concept, request.ExpirationSeconds, request.NumRef, request.PeyBankAccountId, request.Metadata);
        using var message = NewRequest(HttpMethod.Post, "codi/qr");
        message.Content = JsonContent.Create(body, PeyJsonContext.Default.PeyCreateQrBody);

        using var response = await SendAsync(message, cancellationToken);
        var created = await ReadAsync(response, PeyJsonContext.Default.PeyCreateQrResponse, cancellationToken);
        if (string.IsNullOrWhiteSpace(created?.Id) || string.IsNullOrWhiteSpace(created.QrString))
        {
            throw new PeyException("Pey returned a QR without id or qrString.", (int)response.StatusCode, null);
        }

        LogQrCreated(logger, created.Id);
        return new PeyCreatedQr(created.Id, created.QrString);
    }

    public async Task<IReadOnlyList<PeyQrTransaction>> GetQrTransactionsAsync(string peyCodiQrId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(peyCodiQrId);
        var result = new List<PeyQrTransaction>();
        string? nextToken = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var path = "transaction/codi/qr/" + Uri.EscapeDataString(peyCodiQrId)
                + (nextToken is null ? string.Empty : "?nextToken=" + Uri.EscapeDataString(nextToken));
            var transactions = await GetWithOneRetryAsync(path, cancellationToken);
            foreach (var item in transactions?.Items ?? [])
            {
                if (string.IsNullOrWhiteSpace(item.Id))
                {
                    continue;
                }

                result.Add(new PeyQrTransaction(
                    item.Id,
                    string.Equals(item.Status, "PAID", StringComparison.OrdinalIgnoreCase),
                    item.Amount,
                    string.IsNullOrWhiteSpace(item.Currency) ? Money.Mxn : item.Currency,
                    item.DatePaid is { } paid ? DateTimeOffset.FromUnixTimeSeconds(paid) : null));
            }

            nextToken = transactions?.NextToken;
            if (string.IsNullOrEmpty(nextToken))
            {
                break;
            }
        }

        return result;
    }

    private async Task<PeyTransactionPage?> GetWithOneRetryAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var message = NewRequest(HttpMethod.Get, path);
                using var response = await SendAsync(message, cancellationToken);
                return await ReadAsync(response, PeyJsonContext.Default.PeyTransactionPage, cancellationToken);
            }
            catch (PeyException ex) when (ex.IsTransient && attempt == 1)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
        }
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string relativePath)
    {
        var apiKey = options.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new PeyException("MichiPey:Pey:ApiKey is not configured.", null, PeyException.NotConfigured);
        }

        var message = new HttpRequestMessage(method, relativePath);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new PeyException("Pey could not be reached.", null, null, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PeyException("Pey did not answer in time.", null, "TIMEOUT", ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            string? code = null;
            try
            {
                code = (await response.Content.ReadFromJsonAsync(PeyJsonContext.Default.PeyErrorBody, cancellationToken))?.Code;
            }
            catch (JsonException)
            {
                // Not a JSON error body.
            }

            LogPeyError(logger, message.Method.Method, (int)response.StatusCode, code ?? "none");
            throw new PeyException($"Pey answered {(int)response.StatusCode}.", (int)response.StatusCode, code);
        }
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new PeyException("Pey returned an unreadable body.", (int)response.StatusCode, null, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pey created CoDi QR {PeyCodiQrId}")]
    private static partial void LogQrCreated(ILogger logger, string peyCodiQrId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pey {Method} failed with HTTP {StatusCode}, code {Code}")]
    private static partial void LogPeyError(ILogger logger, string method, int statusCode, string code);
}

/// <summary>Parses Pey webhook bodies with the source-generated serializers.</summary>
internal sealed class PeyWebhookPayloadReader : IPeyWebhookPayloadReader
{
    public string? ReadEventType(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, PeyJsonContext.Default.PeyWebhookEnvelope)?.Type;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public PaymentNotice? ReadPaymentReceived(string json)
    {
        PeyPaymentReceivedWebhook? body;
        try
        {
            body = JsonSerializer.Deserialize(json, PeyJsonContext.Default.PeyPaymentReceivedWebhook);
        }
        catch (JsonException)
        {
            return null;
        }

        if (body is null || string.IsNullOrWhiteSpace(body.TransactionId) || string.IsNullOrWhiteSpace(body.CodiQrId)
            || body.Amount is not > 0m || body.DatePaid is null)
        {
            return null;
        }

        return new PaymentNotice(body.TransactionId, body.CodiQrId, decimal.Round(body.Amount.Value, 2), Money.Mxn,
            DateTimeOffset.FromUnixTimeSeconds(body.DatePaid.Value), body.Metadata?.TrackingKey, body.Metadata?.BankCode);
    }
}
