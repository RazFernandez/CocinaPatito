using System.Text.Json.Serialization;

namespace MichiPey.Infrastructure.Pey;

// Wire contracts of the Pey API (https://docs.pey.mx, API version 2026-10-20). Only the fields we use are
// mapped: unknown fields are ignored, so Pey can add fields without breaking us. The payer's CLABE in the
// webhook metadata is deliberately NOT mapped (D20).

/// <summary>Body of <c>POST /codi/qr</c>.</summary>
internal sealed record PeyCreateQrBody(
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("concept")] string Concept,
    [property: JsonPropertyName("expiration")] int Expiration,
    [property: JsonPropertyName("numRef")] string NumRef,
    [property: JsonPropertyName("bankAccountId")] string BankAccountId,
    [property: JsonPropertyName("metadata")] IReadOnlyDictionary<string, string> Metadata);

/// <summary>Response 201 of <c>POST /codi/qr</c>.</summary>
internal sealed record PeyCreateQrResponse(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("qrString")] string? QrString);

/// <summary>Response of <c>GET /transaction/codi/qr/{id}</c>.</summary>
internal sealed record PeyTransactionPage(
    [property: JsonPropertyName("items")] IReadOnlyList<PeyTransactionItem>? Items,
    [property: JsonPropertyName("nextToken")] string? NextToken);

/// <summary>One transaction of a QR.</summary>
internal sealed record PeyTransactionItem(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("amount")] decimal Amount,
    [property: JsonPropertyName("currency")] string? Currency,
    [property: JsonPropertyName("datePaid")] long? DatePaid);

/// <summary>Error body returned by Pey.</summary>
internal sealed record PeyErrorBody(
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("error")] string? Error);

/// <summary>Body of the <c>codi.qr.payment_received</c> webhook.</summary>
internal sealed record PeyPaymentReceivedWebhook(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("transactionId")] string? TransactionId,
    [property: JsonPropertyName("codiQrId")] string? CodiQrId,
    [property: JsonPropertyName("amount")] decimal? Amount,
    [property: JsonPropertyName("datePaid")] long? DatePaid,
    [property: JsonPropertyName("metadata")] PeyWebhookMetadata? Metadata);

/// <summary>Webhook metadata: only the tracking key and the bank code are read.</summary>
internal sealed record PeyWebhookMetadata(
    [property: JsonPropertyName("trackingKey")] string? TrackingKey,
    [property: JsonPropertyName("bankCode")] int? BankCode);

/// <summary>Only the event type, to classify any webhook.</summary>
internal sealed record PeyWebhookEnvelope([property: JsonPropertyName("type")] string? Type);

/// <summary>
/// Source-generated serializers for the Pey contracts (no reflection). Numbers may come as strings;
/// unknown members are skipped.
/// </summary>
[JsonSourceGenerationOptions(
    NumberHandling = JsonNumberHandling.AllowReadingFromString,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(PeyCreateQrBody))]
[JsonSerializable(typeof(PeyCreateQrResponse))]
[JsonSerializable(typeof(PeyTransactionPage))]
[JsonSerializable(typeof(PeyErrorBody))]
[JsonSerializable(typeof(PeyPaymentReceivedWebhook))]
[JsonSerializable(typeof(PeyWebhookEnvelope))]
internal sealed partial class PeyJsonContext : JsonSerializerContext;
