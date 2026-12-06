using Content.Shared.Maps;
using Content.Shared.Procedural;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Builds a structural core in the hole a <c>PrefabDunGen</c> preset leaves for it (<c>ksCoreHole</c>), turned
///         with the preset: core rooms and connector rooms from a <see cref="KsDungeonCorePrototype"/>, added to the
///         same dungeon and recorded in <c>Dungeon.KsCore</c>. Core rooms get their doors from the link and corridor
///         network layers that follow, which keep the core apart from the rest; connector rooms get their two fixed
///         doors here, and are the only ways in.
/// </summary>
public sealed partial class KsCoreDunGen : IDunGenLayer
{
    /// <summary>
    ///     One is picked.
    /// </summary>
    [DataField(required: true)]
    public List<ProtoId<KsDungeonCorePrototype>> Cores = new();

    /// <summary>
    ///     Rooms for the core's room slots, by tag.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist CoreRooms = new();

    /// <summary>
    ///     Used for a slot size <see cref="CoreRooms"/> has no room of.
    /// </summary>
    [DataField]
    public EntityWhitelist? FallbackCoreRooms;

    /// <summary>
    ///     Tried first for the generator slot.
    /// </summary>
    [DataField]
    public EntityWhitelist? GeneratorRooms;

    /// <summary>
    ///     Connector rooms, by the tags of their <c>dungeonRoom</c>.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist ConnectorRooms = new();

    [DataField]
    public int MinConnectors = 2;

    [DataField]
    public int MaxConnectors = 2;

    /// <summary>
    ///     Floor for a room slot no room fits, as <c>PrefabDunGen</c>'s.
    /// </summary>
    [DataField]
    public ProtoId<ContentTileDefinition>? FallbackTile;
}
