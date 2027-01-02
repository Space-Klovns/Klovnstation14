using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Hallucinations.Kinds;

/// <summary>
///     A figure only that player sees.
/// </summary>
public sealed partial class KsFigureHallucination : KsHallucinationKindBase<KsFigureHallucination>
{
    /// <summary>
    ///     Spawned on the client alone, so it should parent to <c>KsBasePrivateFigure</c>.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Figure;

    [DataField]
    public KsHallucinationPlacement Placement = new();

    /// <summary>
    ///     How long the figure stays if nothing makes it vanish first.
    /// </summary>
    [DataField]
    public TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     Played where the figure appears.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;
}
