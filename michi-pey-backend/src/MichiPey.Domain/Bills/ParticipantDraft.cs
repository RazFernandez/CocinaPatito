namespace MichiPey.Domain.Bills;

/// <summary>Participant data supplied when a bill is created.</summary>
/// <param name="Label">Optional nickname such as "Ana" or "Mesa 2". Empty means "Persona N" (D14).</param>
/// <param name="Amount">Share for <see cref="Splitting.SplitMethod.Custom"/>; must be null for an equal split.</param>
public sealed record ParticipantDraft(string? Label, decimal? Amount);
