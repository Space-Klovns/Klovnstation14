using Content.Shared._KS14.Extraction;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     On a raid map entity: what it was made from and where things on it are. Raid maps are never saved, so none of
///         this is a <c>[DataField]</c>.
/// </summary>
/// <remarks>
///     The map itself is plain: air, light and parallax, no grid. The facility is a grid of its own on it,
///         <see cref="GridUid"/>, pinned in place with its tiles locked; every tile below is a tile of that grid.
///         Anything parented straight to the map is outside the facility, in raw bluespace.
/// </remarks>
[RegisterComponent, Access(typeof(KsRaidGenerationJob), typeof(KsRaidLayoutSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsRaidMapComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

    /// <summary>
    ///     The facility's grid.
    /// </summary>
    [ViewVariables]
    public EntityUid GridUid;

    [ViewVariables]
    public int RaidIndex;

    [ViewVariables]
    public ProtoId<KsRaidThemePrototype> Theme;

    [ViewVariables]
    public int Seed;

    /// <summary>
    ///     How many tries it took to make this map.
    /// </summary>
    [ViewVariables]
    public int Attempts;

    [ViewVariables]
    public List<Vector2i> InsertionTiles = new();

    /// <summary>
    ///     Where the extraction points stand, one tile each, as many as the theme asks for.
    /// </summary>
    [ViewVariables]
    public List<Vector2i> ExtractionTiles = new();

    /// <summary>
    ///     The extraction point entities spawned on <see cref="ExtractionTiles"/>; empty when the rule names none.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> ExtractionPoints = new();

    /// <summary>
    ///     Steps by foot from the nearest insertion, reachable tiles only.
    /// </summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> Distance = new();

    /// <summary>
    ///     Reachable rooms only.
    /// </summary>
    [ViewVariables]
    public List<KsRaidRoom> Rooms = new();

    /// <summary>
    ///     The highest <see cref="KsRaidRoom.Zone"/> of any room.
    /// </summary>
    [ViewVariables]
    public int DeepestZone;
}

/// <summary>
///     A room of a raid map that can be walked to from an insertion.
/// </summary>
public sealed class KsRaidRoom
{
    public Box2i Bounds;

    /// <summary>
    ///     Reached tiles with no door.
    /// </summary>
    public List<Vector2i> Tiles = new();

    /// <summary>
    ///     Least distance over <see cref="Tiles"/>.
    /// </summary>
    public int Distance;

    public int Zone;
}
