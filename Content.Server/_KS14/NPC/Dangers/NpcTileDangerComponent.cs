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
    /// </summary>
    [DataField]
    public NpcTileDangerKind Dangers = NpcTileDangerKind.Fire;

    /// <summary>
    ///     NPCs of these factions are not endangered: a garrison's own tesla gates stand down for it. Counted per grid, so
    ///         a faction is exempt from a sort of danger there only if every source of it on the grid exempts that faction.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> ExemptFactions = [];
}
