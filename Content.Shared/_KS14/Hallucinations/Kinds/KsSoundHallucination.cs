using Robust.Shared.Audio;

namespace Content.Shared._KS14.Hallucinations.Kinds;

/// <summary>
///     A sound only that player hears.
/// </summary>
public sealed partial class KsSoundHallucination : KsHallucinationKindBase<KsSoundHallucination>
{
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    /// <summary>
    ///     Where it seems to come from. Null plays it without a position.
    /// </summary>
    [DataField]
    public KsHallucinationPlacement? Placement;
}
