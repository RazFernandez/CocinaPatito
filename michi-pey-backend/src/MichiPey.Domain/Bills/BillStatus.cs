namespace MichiPey.Domain.Bills;

/// <summary>Life cycle of a bill.</summary>
public enum BillStatus
{
    /// <summary>Accepting payments.</summary>
    Open = 1,

    /// <summary>Every participant paid.</summary>
    Settled = 2,

    /// <summary>Cancelled by the staff before any payment.</summary>
    Cancelled = 3,

    /// <summary>Ended by the staff with at least one payment and somebody still pending.</summary>
    Closed = 4,
}

/// <summary>Payment status of one participant.</summary>
public enum ParticipantStatus
{
    /// <summary>Has not paid yet.</summary>
    Pending = 1,

    /// <summary>Payment confirmed with Pey.</summary>
    Paid = 2,
}
