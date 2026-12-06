using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Guidebook;
using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.CrewVehicle.Interior;

/// <summary>
///     A vehicle people walk into: it owns a private map, loaded from <see cref="InteriorPath"/> the first time it is
///         needed, that is its inside.
/// </summary>
/// <remarks>
///     Only <see cref="LivingOccupants"/> is networked, for the client's predicted capacity check: the client has the
///         prototype's data anyway, and <see cref="InteriorMap"/> is only ever known to the server. Clients find a
///         vehicle from the inside through <see cref="KsCrewVehicleInteriorMapComponent"/>.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(KsSharedCrewVehicleInteriorSystem))]
public sealed partial class KsCrewVehicleInteriorComponent : Component
{
    /// <summary>
    ///     The map file of the interior: one unrotated grid, whose front is <see cref="CabinFront"/>.
    /// </summary>
    [DataField(required: true)]
    public ResPath InteriorPath;

    /// <summary>
    ///     The point on the interior grid, in its local coordinates, that sits over the hull's centre.
    /// </summary>
    [DataField]
    public Vector2 InteriorAnchor;

    /// <summary>
    ///     Which way the cabin's front faces on its grid, a cardinal direction: art drawn for a cabin that faces east is
    ///         laid out facing east, and every mapping between the interior and the hull turns by
    ///         <see cref="KsCrewVehicleHullFrame.GetCabinRotation"/> of it.
    /// </summary>
    [DataField]
    public Direction CabinFront = Direction.North;

    /// <summary>
    ///     How much of the light falling on the ground outside reaches the interior, spread over the whole cabin. 0 lets
    ///         none in; 1 lets in all of it over the interior's own ambient light.
    /// </summary>
    [DataField]
    public float OutsideLightBleed = 0.5f;

    /// <summary>
    ///     Whether the world outside is drawn behind the interior, through its windows, for occupants who are not in a
    ///         view seat. False: the inside is all they see; a view seat still looks out.
    /// </summary>
    [DataField]
    public bool OutsideBackdrop = true;

    /// <summary>
    ///     How opaque, seen from inside over the cabin, whatever outside is drawn above the hull is: riders on its roof,
    ///         its roof gun, anyone sorting in front of it. Drawn together as one layer, so they don't show through each
    ///         other. 0 leaves them hidden under the cabin. Only with <see cref="OutsideBackdrop"/>.
    /// </summary>
    [DataField]
    public float AboveHullAlpha = 0.5f;

    /// <summary>
    ///     The cabin's own dim ambient light, added to the interior's light map by the client's interior light overlay.
    ///         The interior map has no <c>MapLight</c> of its own. Black for none.
    /// </summary>
    [DataField]
    public Color CabinAmbient = Color.Black;

    /// <summary>
    ///     Where people get in and out, by doorway id. Every doorway has exactly one
    ///         <see cref="KsCrewVehicleExitComponent"/> door inside naming it.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<string, KsCrewVehicleDoorway> Doorways = new();

    /// <summary>
    ///     How long getting in takes, standing at a doorway.
    /// </summary>
    [DataField]
    public TimeSpan EnterDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How long getting out takes, standing at an exit door.
    /// </summary>
    [DataField]
    public TimeSpan ExitDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How many living people fit inside. The dead, ghosts and things pulled in do not count.
    /// </summary>
    [DataField, GuidebookData]
    public int MaxOccupants = 4;

    /// <summary>
    ///     Nobody gets out while the hull moves faster than this, in metres per second.
    /// </summary>
    [DataField]
    public float MaxExitSpeed = 0.5f;

    /// <summary>
    ///     Dealt to each mob thrown clear when the vehicle is destroyed.
    /// </summary>
    [DataField]
    public DamageSpecifier? EjectDamage;

    /// <summary>
    ///     How long each mob thrown clear when the vehicle is destroyed is knocked down.
    /// </summary>
    [DataField]
    public TimeSpan EjectStun = TimeSpan.Zero;

    /// <summary>
    ///     How far from the hull's centre, in tiles, things thrown out of it are put: rings of eight places each, the
    ///         nearest free one first.
    /// </summary>
    [DataField]
    public List<float> EjectRadii = new() { 1.5f, 2.5f, 3.5f };

    /// <summary>
    ///     Whether a round that penetrates the hull goes on inside, through the cabin and whoever is in its way, and out
    ///         the far side if it still can (<c>KsCrewVehiclePassThroughSystem</c>). False: it goes on outside, as through
    ///         anything else.
    /// </summary>
    [DataField]
    public bool PenetrationPassThrough = true;

    /// <summary>
    ///     The cabin's outline on the interior grid, in its local coordinates, that the hull's body is laid over for a round
    ///         going through. Null: every tile of the grid and every solid piece of the interior on it.
    /// </summary>
    [DataField]
    public Box2? PassThroughBounds;

    /// <summary>
    ///     The part of the hull's body, in the hull's own frame (<see cref="KsCrewVehicleHullFrame"/>), that the cabin is
    ///         and that <see cref="PassThroughBounds"/> is laid over: the crew compartment, with the engine bay and the side
    ///         armour round it. A round whose way through the hull misses it goes on outside, as through anything else, and
    ///         is charged the one hole. Null: the whole of the hull's body.
    /// </summary>
    [DataField]
    public Box2? PassThroughHullBounds;

    /// <summary>
    ///     How many living occupants are inside, as the server last counted them: what <see cref="MaxOccupants"/> is
    ///         checked against.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public int LivingOccupants;

    /// <summary>
    ///     The loaded interior map, once something has needed it. Always null on the client.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? InteriorMap;
}

/// <summary>
///     One way in and out of a crew vehicle.
/// </summary>
[DataDefinition]
public sealed partial class KsCrewVehicleDoorway
{
    /// <summary>
    ///     Where the doorway is on the hull, in the hull's local frame (<see cref="KsCrewVehicleHullFrame"/>), and where
    ///         someone leaving through it lands.
    /// </summary>
    [DataField(required: true)]
    public Vector2 Offset;

    /// <summary>
    ///     How close to <see cref="Offset"/> someone must stand to use it.
    /// </summary>
    [DataField]
    public float Radius = 0.5f;
}
