using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Security;

/// <summary>
///     On a raid map with security fixtures (<c>KsRaidThemePrototype.ConnectorSecurity</c>, <c>KsRaidZone.PassageSecurity</c>):
///         every fixture placed while it was made. Raid maps are never saved, so none of this is a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidSecuritySystem))]
public sealed partial class KsRaidSecurityComponent : Component
{
    [ViewVariables]
    public List<KsRaidSecurityFixture> Fixtures = new();

    /// <summary>
    ///     Every tile a fixture or the field between a pair stands on: the population keeps off them.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> ReservedTiles = new();
}

public enum KsRaidSecurityKind : byte
{
    /// <summary>
    ///     A gate on the tile inside a connector room's outer door.
    /// </summary>
    ConnectorGate,

    /// <summary>
    ///     A pair of forcefield generators across a row of a connector room.
    /// </summary>
    ConnectorForcefield,

    /// <summary>
    ///     A gate in a narrow passage of a zone.
    /// </summary>
    PassageGate,

    /// <summary>
    ///     A row of gates across a belt gate room from wall to wall, or one gate just inside its outer door.
    /// </summary>
    Checkpoint,

    /// <summary>
    ///     A gate on the room tile just inside a door that opens onto a corridor.
    /// </summary>
    DoorwayGate,

    /// <summary>
    ///     A row of gates across a straight hallway from wall to wall.
    /// </summary>
    RowGate,
}

/// <summary>
///     One placed fixture: a gate, a row of gates, or a pair of generators with the field row between them.
/// </summary>
/// <param name="Tiles">The gates' tiles, a row's in order; for a pair, every tile of the row, the generators' included, in order.</param>
/// <param name="Entities">The gates, in the order of <paramref name="Tiles"/>; or the two generators, at the row's two ends.</param>
/// <param name="Connector">Index into <see cref="KsRaidMapComponent.Connectors"/> for a connector's fixture, else -1.</param>
public sealed record KsRaidSecurityFixture(
    KsRaidSecurityKind Kind,
    int Zone,
    List<Vector2i> Tiles,
    List<EntityUid> Entities,
    int Connector);
