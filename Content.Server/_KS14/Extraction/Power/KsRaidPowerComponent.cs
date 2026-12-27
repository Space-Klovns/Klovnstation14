using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     On a raid map with power (<c>KsRaidThemePrototype.Power</c>): its plant and what the plant feeds. Raid maps are
///         never saved, so none of this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidPowerSystem))]
public sealed partial class KsRaidPowerComponent : Component
{
    [ViewVariables]
    public EntityUid? Generator;

    /// <summary>
    ///     <see cref="KsRaidPowerSystem.TrySwitchPower"/> switched the plant off, and the generator's switch has not moved
    ///         since: nothing on the map is to undo that (the repair crew is not sent).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool CutRemotely;

    /// <summary>
    ///     The bus source: the map's bus is live while this is powered.
    /// </summary>
    [ViewVariables]
    public EntityUid? Injector;

    /// <summary>
    ///     Index into <c>KsRaidMapComponent.Rooms</c> of the room the plant stands in.
    /// </summary>
    [ViewVariables]
    public int PlantRoom = -1;

    /// <summary>
    ///     The generator's tile, then the injector's (a plant without a grid); with a grid, the generator's tile, then the
    ///         core strip's three (<see cref="KsRaidStrip.SubstationTile"/>, <see cref="KsRaidStrip.ApcTile"/>,
    ///         <see cref="KsRaidStrip.RelayTile"/>).
    /// </summary>
    [ViewVariables]
    public List<Vector2i> PlantTiles = new();

    /// <summary>
    ///     The tiles <see cref="KsRaidPowerSystem.PlaceCorridorLights"/> hung a light on: nothing else that stands on a
    ///         tile (a turret) is put there.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> CorridorLightTiles = new();

    /// <summary>
    ///     The bus has been live: any change from now on is not the raid opening.
    /// </summary>
    [ViewVariables]
    public bool HasBeenLive;

    /// <summary>
    ///     The state <see cref="KsRaidPowerSystem.TrySwitchPower"/> last switched the plant to, until the bus follows:
    ///         that change is remote, not the plant's. Only until <see cref="RemoteSwitchEnd"/>: a switch that did not
    ///         bring the bus round (a cut cable, an unanchored injector) must not mark the repair that does, later, as
    ///         remote.
    /// </summary>
    [ViewVariables]
    public bool? RemoteSwitch;

    /// <summary>
    ///     How long a bus coming round after a remote switch counts as the switch's doing, plant and districts alike
    ///         (<c>KsRaidPowerSettings.RemoteSwitchWindow</c>, set as the plant is stood).
    /// </summary>
    [ViewVariables]
    public TimeSpan RemoteSwitchWindow;

    /// <summary>
    ///     When <see cref="RemoteSwitch"/> stops counting.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan RemoteSwitchEnd;
}
