using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// A form that, when autonomous, picks up better weapons and holds its best one.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodWeaponSystem))]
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

    /// <summary>Distance over which a farther upgrade loses <see cref="UpgradeDistancePenalty"/>.</summary>
    [DataField]
    public float UpgradeDistanceRange = 10f;

    /// <summary>
    /// How much score a distant upgrade loses, out of one rank.
    /// </summary>
    [DataField]
    public float UpgradeDistancePenalty = 0.2f;
}
