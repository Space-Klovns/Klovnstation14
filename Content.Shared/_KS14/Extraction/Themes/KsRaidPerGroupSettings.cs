namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     The count a hazard places in each group of a zone, shared by every hazard's settings so each keeps the
///         <c>minPerGroup</c> and <c>maxPerGroup</c> keys in YAML.
/// </summary>
[DataDefinition]
public abstract partial class KsRaidPerGroupSettings
{
    [DataField]
    public int MinPerGroup;

    [DataField]
    public int MaxPerGroup;

    /// <summary>
    ///     One draw: <see cref="MinPerGroup"/> to <see cref="MaxPerGroup"/> inclusive (the maximum is raised to the
    ///         minimum when it is lower).
    /// </summary>
    public int Roll(System.Random random)
    {
        return random.Next(MinPerGroup, Math.Max(MinPerGroup, MaxPerGroup) + 1);
    }
}
