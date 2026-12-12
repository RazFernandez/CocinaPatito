using MichiPey.Application.Abstractions;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Payments;
using MichiPey.Domain.Splitting;

namespace MichiPey.Infrastructure.Persistence;

// Row classes read by Dapper (column aliases match property names) and mapping helpers. Status enums are
// stored as upper-case text guarded by CHECK constraints.

internal sealed class BillRow
{
    public Guid Id { get; set; }
    public Guid CreatedByUserId { get; set; }
    public Guid ReceivingBankAccountId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string SplitMethod { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? SettledAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

internal sealed class BillSummaryRow
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal TotalAmount { get; set; }
    public string SplitMethod { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public decimal PaidAmount { get; set; }
    public int ParticipantCount { get; set; }
    public int PaidCount { get; set; }
}

internal sealed class PaymentAlertRow
{
    public Guid Id { get; set; }
    public Guid BillId { get; set; }
    public string BillTitle { get; set; } = string.Empty;
    public string ParticipantLabel { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public decimal AmountPaid { get; set; }
    public decimal AmountExpected { get; set; }
    public DateTime PaidAt { get; set; }
}

internal sealed class ParticipantRow
{
    public Guid Id { get; set; }
    public short Position { get; set; }
    public string Label { get; set; } = string.Empty;
    public decimal ShareAmount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? PaidAt { get; set; }
}

internal sealed class AttemptRow
{
    public Guid Id { get; set; }
    public Guid ParticipantId { get; set; }
    public string PeyCodiQrId { get; set; } = string.Empty;
    public byte[]? QrStringEncrypted { get; set; }
    public short EncryptionKeyVersion { get; set; }
    public decimal AmountRequested { get; set; }
    public string PeyNumRef { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? BurnedAt { get; set; }
    public DateTime? LastCheckedAt { get; set; }
}

internal sealed class AttemptRefRow
{
    public Guid AttemptId { get; set; }
    public Guid ParticipantId { get; set; }
    public Guid BillId { get; set; }
}

internal sealed class LatestIssueRow
{
    public Guid ParticipantId { get; set; }
    public DateTime IssuedAt { get; set; }
}

internal sealed class WebhookRow
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public byte[] PayloadEncrypted { get; set; } = [];
    public short EncryptionKeyVersion { get; set; }
    public string Status { get; set; } = string.Empty;
}

internal sealed class BankAccountRow
{
    public Guid Id { get; set; }
    public string PeyBankAccountId { get; set; } = string.Empty;
    public string Alias { get; set; } = string.Empty;
    public string? ClabeLast4 { get; set; }
    public string CodiStatus { get; set; } = string.Empty;
    public bool IsDefault { get; set; }

    public BankAccount ToModel() => new(Id, PeyBankAccountId, Alias, ClabeLast4, CodiStatus, IsDefault);
}

internal sealed class StaffUserRow
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? DeletedAt { get; set; }

    public StaffUser ToModel() => new(Id, DisplayName, PasswordHash, Status == "ACTIVE" && DeletedAt is null);
}

internal sealed class StaffProfileRow
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public byte[] EmailEncrypted { get; set; } = [];
    public short EncryptionKeyVersion { get; set; }
    public bool TermsAccepted { get; set; }
}

internal sealed class LoginFailureStatsRow
{
    public int DeviceFailures { get; set; }
    public DateTime? DeviceLastFailure { get; set; }
    public int EmailFailures { get; set; }
    public DateTime? EmailLastFailure { get; set; }
}

internal sealed class RefreshTokenRow
{
    public Guid Id { get; set; }
    public Guid StaffUserId { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTime IssuedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? SessionId { get; set; }
    public Guid? ReplacedById { get; set; }

    public RefreshTokenRecord ToModel() =>
        new(Id, StaffUserId, TokenHash, Db.Utc(IssuedAt), Db.Utc(ExpiresAt), Db.Utc(RevokedAt), SessionId, ReplacedById);
}

/// <summary>Conversions between database values and domain types.</summary>
internal static class Db
{
    public static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? Utc(DateTime? value) => value is { } v ? Utc(v) : null;

    public static string Text<TEnum>(TEnum value)
        where TEnum : struct, Enum => value.ToString().ToUpperInvariant();

    public static TEnum Parse<TEnum>(string value)
        where TEnum : struct, Enum => Enum.Parse<TEnum>(value.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true);

    public static string? Text(UnexpectedPaymentReason? reason) => reason switch
    {
        null => null,
        UnexpectedPaymentReason.UnknownQr => "UNKNOWN_QR",
        UnexpectedPaymentReason.AmountMismatch => "AMOUNT_MISMATCH",
        UnexpectedPaymentReason.Overpaid => "OVERPAID",
        UnexpectedPaymentReason.AlreadyPaid => "ALREADY_PAID",
        UnexpectedPaymentReason.BillCancelled => "BILL_CANCELLED",
        UnexpectedPaymentReason.BillClosed => "BILL_CLOSED",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    public static Bill ToBill(BillRow row, IEnumerable<ParticipantRow> participants) => Bill.Rehydrate(
        new BillState(row.Id, row.CreatedByUserId, row.ReceivingBankAccountId, row.CurrencyCode.Trim(), row.Title, row.TotalAmount,
            Parse<SplitMethod>(row.SplitMethod), Parse<BillStatus>(row.Status), Utc(row.CreatedAt), Utc(row.SettledAt), Utc(row.CancelledAt),
            Utc(row.ClosedAt)),
        participants.Select(p => BillParticipant.Rehydrate(p.Id, p.Position, p.Label, p.ShareAmount, Parse<ParticipantStatus>(p.Status), Utc(p.PaidAt))));

    public static CodiQrAttempt ToAttempt(AttemptRow row, string? qrString) => CodiQrAttempt.Rehydrate(new CodiQrAttemptState(
        row.Id, row.ParticipantId, row.PeyCodiQrId, qrString, row.AmountRequested, PeyNumRef.Parse(row.PeyNumRef.Trim()),
        Parse<QrAttemptStatus>(row.Status), Utc(row.IssuedAt), Utc(row.ExpiresAt), Utc(row.BurnedAt), Utc(row.LastCheckedAt)));
}
