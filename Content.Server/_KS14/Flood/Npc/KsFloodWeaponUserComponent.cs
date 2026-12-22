using Content.Server._KS14.NPC.Dangers;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// A form that, when autonomous, picks up better weapons, holds its best one and throws grenades.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodWeaponSystem))]
public sealed partial class KsFloodWeaponUserComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextCheck;

    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>The grenade it is currently keeping away from.</summary>
    [ViewVariables]
    public EntityUid? LastThrownGrenade;

    /// <summary>A melee weapon must deal more than this to be worth holding.</summary>
    [DataField]
    public float MinimumMeleeDamage = 15f;

    [DataField]
    public ProtoId<TagPrototype> GrenadeTag = "HandGrenade";

    [DataField]
    public float ThrowMaxRange = 7f;

    /// <summary>Enemies this close are not worth a grenade.</summary>
    [DataField]
    public float ThrowMinRange = 3f;

    /// <summary>How far around it loose grenades are looked for.</summary>
    [DataField]
    public float GrenadeSearchRange = 1.4f;

    [DataField]
    public float PickupRange = 1.5f;

    /// <summary>Distance over which a farther upgrade loses <see cref="UpgradeDistancePenalty"/>.</summary>
    [DataField]
    public float UpgradeDistanceRange = 10f;

    [DataField]
    public float UpgradeDistancePenalty = 0.2f;

    /// <summary>How far from its own grenade it tries to get.</summary>
    [DataField]
    public float GrenadeClearance = 6f;

    [DataField]
    public int RetreatSearchTiles = 7;

    /// <summary>A retreat destination must be in clear reach up to this far.</summary>
    [DataField]
    public float RetreatSightRange = 10f;

    [DataField]
    public NpcTileDangerKind GrenadeDanger = NpcTileDangerKind.Blast | NpcTileDangerKind.Flash;
}
