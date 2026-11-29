namespace MichiPey.Domain.Common;

/// <summary>Creates time-ordered identifiers (UUID version 7), matching PostgreSQL's <c>uuidv7()</c>.</summary>
public static class IdGenerator
{
    /// <summary>Returns a new UUIDv7 based on the given clock.</summary>
    /// <param name="timeProvider">Clock; tests pass a fake one.</param>
    public static Guid New(TimeProvider timeProvider) => Guid.CreateVersion7(timeProvider.GetUtcNow());
}
