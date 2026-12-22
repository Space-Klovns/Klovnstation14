using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// The hive's leader: watches through a remote view and directs the autonomous forms.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsSharedFloodViewSystem))]
public sealed partial class KsFloodOverseerComponent : Component
{
    public override bool SendOnlyToOwner => true;

    /// <summary>
    /// The view the overseer is currently looking through.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? View;

    /// <summary>
    /// The view an overseer looks through.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodViewComponent> ViewPrototype = "KsFloodView";

    /// <summary>
    /// How far from the overseer, or its view, an order can be given.
    /// </summary>
    [DataField]
    public float OrderRange = 15f;

    /// <summary>
    /// How far from where the order was given forms obey it.
    /// </summary>
    [DataField]
    public float CommandRange = 35f;

    /// <summary>
    /// How far around an ordered tile to look for an enemy to attack.
    /// </summary>
    [DataField]
    public float EnemySearchRange = 0.6f;

    /// <summary>
    /// How close to the ordered tile's center an enemy must be to be attacked.
    /// </summary>
    [DataField]
    public float EnemySnapRange = 0.75f;

    /// <summary>
    /// Spawned to mark a rally order.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodOrderMarkerComponent> RallyMarkerPrototype = "KsFloodRallyMarker";

    /// <summary>
    /// Spawned to mark an attack order.
    /// </summary>
    [DataField]
    public EntProtoId<KsFloodOrderMarkerComponent> AttackMarkerPrototype = "KsFloodAttackMarker";
}
