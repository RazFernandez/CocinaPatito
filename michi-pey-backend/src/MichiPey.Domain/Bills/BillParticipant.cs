using MichiPey.Domain.Common;

namespace MichiPey.Domain.Bills;

/// <summary>
/// One person of a bill. People who pay have no account: they are identified only by their position
/// and an optional label (D9, D14). Their payer data (CLABE, name) is never stored (D20).
/// </summary>
public sealed class BillParticipant
{
    /// <summary>Maximum label length.</summary>
    public const int MaxLabelLength = 40;

    internal BillParticipant(Guid id, int position, string label, decimal shareAmount, ParticipantStatus status, DateTimeOffset? paidAt)
    {
        Id = id;
        Position = position;
        Label = label;
        ShareAmount = shareAmount;
        Status = status;
        PaidAt = paidAt;
    }

    /// <summary>Identifier (UUIDv7).</summary>
    public Guid Id { get; }

    /// <summary>Position in the bill, 1 to 20.</summary>
    public int Position { get; }

    /// <summary>Label shown to the staff.</summary>
    public string Label { get; }

    /// <summary>Amount this participant pays.</summary>
    public decimal ShareAmount { get; }

    /// <summary>Payment status.</summary>
    public ParticipantStatus Status { get; private set; }

    /// <summary>When the payment was confirmed.</summary>
    public DateTimeOffset? PaidAt { get; private set; }

    /// <summary>True once the payment is confirmed.</summary>
    public bool IsPaid => Status == ParticipantStatus.Paid;

    /// <summary>Default label for a position (D14).</summary>
    /// <param name="position">Position, 1 to 20.</param>
    /// <example><code>BillParticipant.DefaultLabel(2); // "Persona 2"</code></example>
    public static string DefaultLabel(int position) => $"Persona {position}";

    /// <summary>Normalises an optional label: blank becomes <see cref="DefaultLabel"/>.</summary>
    /// <param name="label">Raw label.</param>
    /// <param name="position">Position used for the default.</param>
    public static string NormaliseLabel(string? label, int position) =>
        string.IsNullOrWhiteSpace(label) ? DefaultLabel(position) : TextRules.Require(label, MaxLabelLength, "label");

    /// <summary>Rebuilds a participant read from the database.</summary>
    /// <param name="id">Identifier.</param>
    /// <param name="position">Position.</param>
    /// <param name="label">Label.</param>
    /// <param name="shareAmount">Share.</param>
    /// <param name="status">Status.</param>
    /// <param name="paidAt">Payment time.</param>
    public static BillParticipant Rehydrate(Guid id, int position, string label, decimal shareAmount, ParticipantStatus status, DateTimeOffset? paidAt) =>
        new(id, position, label, shareAmount, status, paidAt);

    internal void MarkPaid(DateTimeOffset paidAt)
    {
        if (IsPaid)
        {
            throw new DomainException(DomainErrors.ParticipantAlreadyPaid, "The participant already paid.");
        }

        Status = ParticipantStatus.Paid;
        PaidAt = paidAt;
    }
}
