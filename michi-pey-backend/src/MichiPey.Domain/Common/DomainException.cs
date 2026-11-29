namespace MichiPey.Domain.Common;

/// <summary>
/// A business rule was violated. <see cref="Code"/> is a stable, machine-readable identifier that the
/// API maps to an HTTP status and returns to the client; the message is for developers and logs.
/// </summary>
/// <example>
/// <code>
/// throw new DomainException(DomainErrors.TooManyParticipants, "A bill accepts at most 20 people.");
/// </code>
/// </example>
public sealed class DomainException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="code">One of the constants in <see cref="DomainErrors"/>.</param>
    /// <param name="message">Developer-facing description. Must not contain personal data.</param>
    public DomainException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>Stable error code, e.g. <c>SHARE_BELOW_MINIMUM</c>.</summary>
    public string Code { get; }
}
