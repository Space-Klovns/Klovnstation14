namespace Content.Shared._KS14.Extraction.Themes.Security;

/// <summary>
///     How many sites of one kind of gate a group gets (a sector; the belt, the core): between <see cref="Min"/> and
///         <see cref="Max"/>, drawn once per group. <see cref="Max"/> 0, the default, places none and draws nothing.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidGateCount
{
    [DataField]
    public int Min;

    [DataField]
    public int Max;
}
