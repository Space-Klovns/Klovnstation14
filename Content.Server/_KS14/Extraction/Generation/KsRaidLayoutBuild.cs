using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     One <see cref="KsRaidLayoutSystem.TryBuildLayout"/> under way: what it was given, and what its steps have made of
///         it so far. Written to the raid map only once every step has passed.
/// </summary>
internal sealed class KsRaidLayoutBuild
{
    public required IReadOnlyList<DungeonRoom> DungeonRooms;
    public required KsRaidThemePrototype Theme;
    public required System.Random Random;
    public KsDungeonCore? Core;
    public KsDungeonSectors? Sectors;
    public KsRaidDungeonRoomRecords? RoomRecords;
    public KsRaidSpecialRoomPlan? SpecialRoomPlan;

    public Dictionary<Vector2i, KsTileWalkFlags> Tiles = new();

    /// <summary>
    ///     The walkable network that is played.
    /// </summary>
    public HashSet<Vector2i> Component = new();

    public readonly List<KsRaidRoom> Rooms = new();

    /// <summary>
    ///     Index into <see cref="Rooms"/> by index into <see cref="DungeonRooms"/>, for the rooms that are played.
    /// </summary>
    public readonly Dictionary<int, int> RaidRoomOf = new();

    public List<int> SpecialRooms = new();
    public readonly List<KsRaidConnector> Connectors = new();
    public readonly List<KsRaidGate> Gates = new();
    public readonly List<KsRaidSector> RaidSectors = new();

    public readonly List<Vector2i> InsertionCandidates = new();
    public readonly List<Vector2i> AvoidedInsertionCandidates = new();
    public readonly List<Vector2i> ExtractionPool = new();
    public Predicate<Vector2i>? FarEnough;

    public List<Vector2i> Insertions = new();
    public Dictionary<Vector2i, int> Distance = new();
    public List<Vector2i> RoomExits = new();
    public List<int> RetiredExitRooms = new();
    public List<Vector2i> Extractions = new();

    public bool RingZones => Theme.HasRingZones();

    /// <summary>
    ///     The zones the outer rooms share: with a core, every zone but the deepest.
    /// </summary>
    public int OuterZoneCount => Core == null ? Theme.Zones.Count : Math.Max(Theme.Zones.Count - 1, 1);
}
