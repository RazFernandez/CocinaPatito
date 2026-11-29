namespace MichiPey.Domain.Splitting;

/// <summary>How a bill total is divided among its participants.</summary>
public enum SplitMethod
{
    /// <summary>Same share for everybody; leftover cents go one by one from position 1 (D13).</summary>
    Equal = 1,

    /// <summary>Each participant has an amount chosen by the staff; they must add up to the total.</summary>
    Custom = 2,
}
