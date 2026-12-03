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
}
