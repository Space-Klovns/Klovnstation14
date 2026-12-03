using Content.Shared._KS14.Extraction;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     On a raid map entity: what it was made from and where things on it are. Raid maps are never saved, so none of
///         this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidGenerationJob), Other = AccessPermissions.Read)]
public sealed partial class KsRaidMapComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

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
