namespace Content.Shared.Procedural;

// Same-folder partial of DungeonRoomPackPrototype (CONTRIBUTING §3).
public sealed partial class DungeonRoomPackPrototype
{
    /// <summary>
    ///     Only used by a <c>PrefabDunGen</c> that lists this pack in <c>ksPacks</c>. Keeps fork packs out of stock
    ///         configs, which use every pack of the right size.
    /// </summary>
    [DataField]
    public bool KsOptIn;
}
