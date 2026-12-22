using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// A form that, when autonomous, picks up better weapons and holds its best one.
/// </summary>
[RegisterComponent, Access(typeof(KsFloodWeaponSystem))]
public sealed partial class KsFloodWeaponUserComponent : Component
{
    [DataField]
    public ProtoId<TagPrototype> GrenadeTag = "HandGrenade";

    [DataField]
    public float PickupRange = 1.5f;

    /// <summary>Distance over which a farther upgrade loses <see cref="UpgradeDistancePenalty"/>.</summary>
    [DataField]
    public float UpgradeDistanceRange = 10f;

    [DataField]
    public float UpgradeDistancePenalty = 0.2f;
}
