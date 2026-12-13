using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Home;

/// <summary>
///     Where an NPC was posted, and how far from there it goes: what it hears, what it hunts, how far it chases, and
///         walking back once things are quiet. Opt-in: an NPC without it goes wherever a fight takes it, as ever, and
///         every leash at 0 is off.
/// </summary>
[RegisterComponent]
[Access(typeof(NpcHomeSystem))]
public sealed partial class NpcHomeComponent : Component
{
    /// <summary>
    ///     Where it belongs, relative to its grid. Left unset, it is where the NPC stands at map init, or when the
    ///         component is added to one already initialised.
    /// </summary>
    [DataField]
    public EntityCoordinates? Home;

    /// <summary>
    ///     Tiles from home, in a straight line. A disturbance further than this is not heard, and nothing it hears
    ///         further than this from its squad's leader's home is hunted. 0: no limit.
    /// </summary>
    [DataField]
    public float HearingLeash;

    /// <summary>
    ///     Tiles from home, in a straight line, for a hostile it has seen: it hunts one lost no further than this from
    ///         its squad's leader's home, gives up a hunt whose guess at the hostile goes past it, and walks no further out
    ///         than this, whatever it was told or is chasing. At the edge it stands and fights from there. Meant to be
    ///         larger than <see cref="HearingLeash"/>. 0: no limit.
    /// </summary>
    [DataField]
    public float ChaseLeash;

    /// <summary>
    ///     Tiles. Further than this from home, with nothing going on and stood down from the last fight, it walks back:
    ///         the squad's leader, or one on its own, and the rest follow it as they always do. 0: it stays where it ends up.
    /// </summary>
    [DataField]
    public float ReturnDistance = 3f;

    /// <summary>
    ///     The virtual marker its HTN keeps while it has not stood down from a fight. It does not walk home while it has it.
    /// </summary>
    [DataField]
    public string CombatMarker = "OpInCombat";

    /// <summary>
    ///     On an errand far from its post (see <c>KsNpcRepairCrewSystem</c>): no leash holds it, and it does not walk back to
    ///         its post until the errand is over. Set through <see cref="NpcHomeSystem.SetAway"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Away;
}
