using Content.Shared._KS14.Extraction.Purge;

namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     On a raid map with a purge clock: which stage's look its bus lights have, and which lights were given it.
///         Raid maps are never saved, so none of this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidPurgeLightsSystem))]
public sealed partial class KsRaidPurgeLightingComponent : Component
{
    /// <summary>
    ///     The clock's sequence, looked up once when this was added, so no tick indexes the prototype.
    /// </summary>
    [ViewVariables]
    public KsRaidPurgeSequencePrototype Sequence = default!;

    /// <summary>
    ///     The index of the stage whose look the lights have, as <c>KsRaidPurgeSequencePrototype.GetStage</c> gives it;
    ///         -1 before the first.
    /// </summary>
    [ViewVariables]
    public int Stage = -1;

    /// <summary>
    ///     The lights changed for the stage, to give back when it ends.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Lights = new();
}
