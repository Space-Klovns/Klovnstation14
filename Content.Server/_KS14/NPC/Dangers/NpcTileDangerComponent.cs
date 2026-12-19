using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Dangers;

/// <summary>
///     Makes the whole tile this entity is on dangerous to walk onto, for NPCs that avoid that sort of danger. See
///         <see cref="NpcAvoidsTileDangerComponent"/>.
/// </summary>
[RegisterComponent]
public sealed partial class NpcTileDangerComponent : Component
{
    /// <summary>
    ///     What the tile poses. <see cref="NpcTileDangerKind.None"/> while the source is inactive: an unpowered tesla gate.
    ///         Changed only through <see cref="PathfindingSystem.SetTileDangers"/>, which keeps the impassable dangers up to
    ///         date with it.
    /// </summary>
    [DataField, Access(typeof(PathfindingSystem), Other = AccessPermissions.Read), ViewVariables(VVAccess.ReadOnly)]
    public NpcTileDangerKind Dangers = NpcTileDangerKind.Fire;

    /// <summary>
    ///     NPCs of these factions are not endangered: a garrison's own tesla gates stand down for it. Counted per grid, so
    ///         a faction is exempt from a sort of danger there only if every source of it on the grid exempts that faction.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> ExemptFactions = [];

    /// <summary>
    ///     When set, the dangers are posed on these tiles of the source's grid instead of the tile under it. Written only
    ///         through <see cref="PathfindingSystem.SetTileDangerArea"/>, which rebuilds the impassable layer.
    /// </summary>
    [Access(typeof(PathfindingSystem), Other = AccessPermissions.Read), ViewVariables(VVAccess.ReadOnly)]
    public List<Vector2i>? Area;
}
