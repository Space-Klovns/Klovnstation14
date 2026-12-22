using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// A nest that releases carriers, gives off gas and lays carpet around itself.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodGrowthSystem))]
public sealed partial class KsFloodGrowthComponent : Component
{
    // Only sent to those who may know the countdown: KsSharedFloodGrowthSystem.CanSeeTimer.
    public override bool SessionSpecific => true;

    /// <summary>
    /// What keeps the next carrier from coming, if anything. The countdown is not shown meanwhile.
    /// </summary>
    [DataField, AutoNetworkedField]
    public KsFloodSpawnHold Hold;

    /// <summary>
    /// When the next carrier comes. Zero on a predicted growth, which has no deadline from the server yet.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField, AutoNetworkedField]
    public TimeSpan NextSpawn;

    /// <summary>
    /// Whether the growth has warned of the coming carrier.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Warned;

    /// <summary>
    /// What the growth releases.
    /// </summary>
    [DataField]
    public EntProtoId SpawnPrototype = "KsFloodCarrier";

    /// <summary>
    /// The time from one carrier to the next.
    /// </summary>
    [DataField]
    public TimeSpan SpawnInterval = TimeSpan.FromSeconds(120);

    /// <summary>
    /// How long before a carrier comes the growth warns of it.
    /// </summary>
    [DataField]
    public TimeSpan WarningTime = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The living carriers it released.
    /// </summary>
    [DataField]
    public List<EntityUid> Offspring = new();

    /// <summary>
    /// How many of its carriers may live at once.
    /// </summary>
    [DataField]
    public int MaxOffspring = 3;

    /// <summary>
    /// How many living forms within <see cref="CrowdRange"/> hold it.
    /// </summary>
    [DataField]
    public int CrowdLimit = 3;

    /// <summary>
    /// How far around itself it looks for <see cref="CrowdLimit"/>, in tiles.
    /// </summary>
    [DataField]
    public float CrowdRange = 7f;

    /// <summary>
    /// When it next gives off ammonia.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextAmmonia;

    /// <summary>
    /// The time between two releases of ammonia.
    /// </summary>
    [DataField]
    public TimeSpan AmmoniaInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How much ammonia it gives off at a time.
    /// </summary>
    [DataField]
    public float AmmoniaMoles = 3.5f;

    /// <summary>
    /// When it next lays carpet and gives off nitrous oxide.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpread;

    /// <summary>
    /// The time between two spreads.
    /// </summary>
    [DataField]
    public TimeSpan SpreadInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How much nitrous oxide it gives off with each spread.
    /// </summary>
    [DataField]
    public float NitrousOxideMoles = 5.5f;

    /// <summary>
    /// How many tiles of carpet it lays with each spread.
    /// </summary>
    [DataField]
    public int SpreadTiles = 1;

    /// <summary>
    /// It lays no carpet while there are this many tiles of it within <see cref="CarpetRange"/>.
    /// </summary>
    [DataField]
    public int CarpetLimit = 12;

    /// <summary>
    /// How far around itself it looks for <see cref="CarpetLimit"/>, in tiles.
    /// </summary>
    [DataField]
    public float CarpetRange = 4f;
}
