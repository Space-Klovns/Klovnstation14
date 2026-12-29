using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc.Weapons;

/// <summary>
/// A form that, when autonomous, picks up better weapons and holds its best one.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodWeaponSystem))]
public sealed partial class KsFloodWeaponUserComponent : Component
{
    /// <summary>
    /// Tag that makes an item count as a grenade.
    /// </summary>
    [DataField]
    public ProtoId<TagPrototype> GrenadeTag = "HandGrenade";

    /// <summary>
    /// How close an item must be to be picked up.
    /// </summary>
    [DataField]
    public float PickupRange = 1.5f;

    /// <summary>
    /// How close a living hostile in sight must be for the form to be in a fight.
    /// </summary>
    [DataField]
    public float FightRange = 5f;

    /// <summary>
    /// How far it goes for a weapon while in a fight.
    /// </summary>
    [DataField]
    public float FightingSearchRange = 3f;

    /// <summary>
    /// How long it ignores a weapon it could not get to.
    /// </summary>
    [DataField]
    public TimeSpan IgnoreDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long it ignores a weapon it got to but could not take. Longer than a walk there and back, or it would turn back
    /// for the same one each time it passes.
    /// </summary>
    [DataField]
    public TimeSpan RefusedDuration = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Weapons it could not get to or take, and when it may try each again.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> IgnoredWeapons = new();

    /// <summary>
    /// How long an answer to whether there is a hostile to fight stands before it is looked into again.
    /// </summary>
    [DataField]
    public TimeSpan HostileCheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// Whether there was a hostile to fight when it last looked.
    /// </summary>
    [ViewVariables]
    public bool HostileNear;

    /// <summary>
    /// When it next looks for one.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextHostileCheck;
}
