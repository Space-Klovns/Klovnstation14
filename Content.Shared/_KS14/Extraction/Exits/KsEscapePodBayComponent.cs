using Content.Shared._KS14.SupplyPod;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a facility escape pod bay: it launches no one while it has no power. The bay is a power
///         load of its raid map's bus (<c>KsPowerBusLoad</c>), so on a map with the district grid it follows its own
///         district's strip and the district's strip-less neighbours follow the core, with no lookup of ours. Only
///         settings: the bay's lines and sounds, which the client reads from the prototype as the server does, and the
///         pod its contractors board.
/// </summary>
[RegisterComponent]
public sealed partial class KsEscapePodBayComponent : Component
{
    /// <summary>
    ///     What the bay says to someone who uses it unpowered, and what a use refused for it shows on examine.
    /// </summary>
    [DataField]
    public LocId NoPowerMessage = "ks-escape-pod-bay-no-power";

    [DataField]
    public SoundSpecifier? NoPowerSound;

    /// <summary>
    ///     What the bay says, and plays, to everyone near when its power returns.
    /// </summary>
    [DataField]
    public LocId PowerRestoredMessage = "ks-escape-pod-bay-power-restored";

    [DataField]
    public SoundSpecifier? PowerRestoredSound;

    /// <summary>
    ///     What the bay says, and plays, to everyone near when its power goes.
    /// </summary>
    [DataField]
    public LocId PowerLostMessage = "ks-escape-pod-bay-power-lost";

    [DataField]
    public SoundSpecifier? PowerLostSound;

    /// <summary>
    ///     The pod a contractor the bay accepts boards: spawned grounded on the bay's tile with them inside, launched,
    ///         and gone at the top of its climb, the Pobeg having picked it up; their extraction finishes there. Null for
    ///         none: the bay then extracts at once, as a beacon does.
    /// </summary>
    [DataField]
    public EntProtoId<SupplyPodComponent>? PodPrototype;
}
