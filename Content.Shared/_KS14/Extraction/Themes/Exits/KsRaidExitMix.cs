namespace Content.Shared._KS14.Extraction.Themes.Exits;

/// <summary>
///     How a raid's extraction points are mixed: <see cref="Conditional"/> of them are drawn by weight from
///         <see cref="Kinds"/> (with replacement: two of one kind can come up), the rest are the rule's plain point.
///         However the numbers are set, at least <see cref="MinUnconditional"/> plain points are kept, and never fewer
///         than one.
/// </summary>
/// <example>
///     <code>
///     exits:
///       minUnconditional: 1
///       conditional: 2
///       kinds:
///       - prototype: KsRaidEscapePodBay
///         weight: 2
///       - prototype: KsRaidExtractionTollGate
///     </code>
/// </example>
[DataDefinition]
public sealed partial class KsRaidExitMix
{
    /// <summary>
    ///     The fewest plain extraction points a raid keeps; read as at least 1.
    /// </summary>
    [DataField]
    public int MinUnconditional = 1;

    /// <summary>
    ///     How many extraction points are drawn from <see cref="Kinds"/>, at most the theme's extraction count less
    ///         <see cref="MinUnconditional"/>.
    /// </summary>
    [DataField]
    public int Conditional;

    [DataField]
    public List<KsRaidExitKind> Kinds = new();
}
