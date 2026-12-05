using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared.Procedural.DungeonGenerators;

// Same-folder partial of PrefabDunGen (CONTRIBUTING §3).
public sealed partial class PrefabDunGen
{
    /// <summary>
    ///     The room packs this layer may use. Null: every pack that is not <c>ksOptIn</c>, as upstream.
    /// </summary>
    [DataField]
    public List<ProtoId<DungeonRoomPackPrototype>>? KsPacks;

    /// <summary>
    ///     Rooms placed exactly once each, in a slot of the preset in the region each names, whatever the whitelist. A
    ///         raid sets this per generation on a copy of its config. One that fits no slot is recorded in
    ///         <see cref="Dungeon.KsMissingSpecialRooms"/>, never dropped silently. Null or empty: upstream behaviour,
    ///         with no extra draw.
    /// </summary>
    [DataField]
    public List<KsSpecialRoomRequest>? KsSpecialRooms;
}
