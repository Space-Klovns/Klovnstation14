using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Population;

/// <summary>
///     What one pass of <see cref="KsRaidPopulationSystem.Populate"/> shares between its rooms: the map and theme it
///         fills, the one random stream every draw comes from, and the per-raid bookkeeping. State only; the system
///         does the filling.
/// </summary>
public sealed class KsRaidPopulationRun
{
    public readonly EntityUid RaidMapUid;

    public readonly Entity<MapGridComponent> Grid;

    public readonly KsRaidThemePrototype Theme;

    /// <summary>
    ///     Walking steps from the nearest insertion, per tile.
    /// </summary>
    public readonly IReadOnlyDictionary<Vector2i, int> Distance;

    /// <summary>
    ///     The tiles that stay empty, and receives every tile used.
    /// </summary>
    public readonly HashSet<Vector2i> Reserved;

    public readonly System.Random Random;

    /// <summary>
    ///     How many of each entity the raid has so far, for <see cref="KsRaidNpcEntry.MaxPerRaid"/>.
    /// </summary>
    public readonly Dictionary<EntProtoId, int> Placed = new();

    /// <summary>
    ///     The most of each capped entity one raid may have: the highest <see cref="KsRaidNpcEntry.MaxPerRaid"/> over
    ///         the theme's entries for it.
    /// </summary>
    public readonly Dictionary<EntProtoId, int> CapOfEntity = new();

    /// <summary>
    ///     How many of the rooms still to fill, the current one included, could take each capped entity.
    /// </summary>
    public readonly Dictionary<EntProtoId, int> RoomsLeftFor = new();

    /// <summary>
    ///     The reinforcement groups planned so far, by <see cref="KsRaidReinforcementGroup.KeyOf"/>.
    /// </summary>
    public readonly Dictionary<int, KsRaidReinforcementGroup> Groups = new();

    /// <summary>
    ///     The tiles of the strays standing at the opening (<see cref="KsRaidZone.Strays"/>), which the zones' own NPCs
    ///         keep their distance from.
    /// </summary>
    public readonly List<Vector2i> StrayTiles = new();

    /// <summary>
    ///     NPCs spawned so far.
    /// </summary>
    public int Npcs;

    public KsRaidPopulationRun(
        EntityUid raidMapUid,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        IReadOnlyDictionary<Vector2i, int> distance,
        HashSet<Vector2i> reserved,
        System.Random random)
    {
        RaidMapUid = raidMapUid;
        Grid = grid;
        Theme = theme;
        Distance = distance;
        Reserved = reserved;
        Random = random;
    }
}
