using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     On a raid map with hazards: everything its generation placed. Raid maps are never saved, so none of this is a
///         <c>[DataField]</c>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidHazardSystem), typeof(KsRaidBreachSystem), typeof(KsRaidHazardLightSystem), Other = AccessPermissions.Read)]
public sealed partial class KsRaidHazardComponent : Component
{
    /// <summary>
    ///     The turret control console.
    /// </summary>
    [ViewVariables]
    public EntityUid? Console;

    /// <summary>
    ///     Index into <see cref="KsRaidMapComponent.Rooms"/> of the control room; -1 if there is none.
    /// </summary>
    [ViewVariables]
    public int ControlRoom = -1;

    [ViewVariables]
    public List<EntityUid> Turrets = new();

    [ViewVariables]
    public List<EntityUid> Tripwires = new();

    /// <summary>
    ///     Indices into <see cref="KsRaidMapComponent.Rooms"/>.
    /// </summary>
    [ViewVariables]
    public List<int> HotRooms = new();

    [ViewVariables]
    public List<KsRaidBreach> Breaches = new();

    /// <summary>
    ///     Tiles the population keeps off: turret tiles, beam tiles, every hot-room and island tile.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> ReservedTiles = new();

    /// <summary>
    ///     How many gate or row sites have been given their hazard light so far; its parity picks the jamb of the next,
    ///         so successive gates alternate.
    /// </summary>
    [ViewVariables]
    public int LightSites;
}

public enum KsRaidBreachKind : byte
{
    /// <summary>
    ///     A band across a room is cut away, so its halves are two ends of a detour.
    /// </summary>
    Cut,

    /// <summary>
    ///     A patch of floor is left in the void.
    /// </summary>
    Island,
}

/// <param name="Room">Index into <see cref="KsRaidMapComponent.Rooms"/>.</param>
/// <param name="Carved">The tiles cut away.</param>
/// <param name="Island">The tiles of an island that is left; empty for a cut.</param>
public sealed record KsRaidBreach(int Room, KsRaidBreachKind Kind, List<Vector2i> Carved, List<Vector2i> Island);
