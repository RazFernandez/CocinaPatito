namespace MichiPey.Domain.Splitting;

/// <summary>
/// Group-size rules (decisions D11 and D12): 1 to 20 people, and a minimum share per person that
/// depends on how many people split the bill.
/// </summary>
/// <example>
/// <code>
/// SplitPolicy.MinimumShare(1);  // 0.01
/// SplitPolicy.MinimumShare(4);  // 10.00
/// SplitPolicy.MinimumShare(12); // 20.00
/// </code>
/// </example>
public static class SplitPolicy
{
    /// <summary>Smallest group.</summary>
    public const int MinParticipants = 1;

    /// <summary>Largest group (D11).</summary>
    public const int MaxParticipants = 20;

    /// <summary>Minimum share per person for the group size (D12).</summary>
    /// <param name="participantCount">Number of people, 1 to 20.</param>
    /// <exception cref="ArgumentOutOfRangeException">The count is outside 1..20.</exception>
    public static decimal MinimumShare(int participantCount) => participantCount switch
    {
        1 => 0.01m,
        >= 2 and <= 5 => 10.00m,
        >= 6 and <= MaxParticipants => 20.00m,
        _ => throw new ArgumentOutOfRangeException(nameof(participantCount), participantCount, "A bill has 1 to 20 participants."),
    };

    /// <summary>True when the count is between 1 and 20.</summary>
    /// <param name="participantCount">Number of people.</param>
    public static bool IsValidCount(int participantCount) =>
        participantCount is >= MinParticipants and <= MaxParticipants;
}
