namespace Content.Shared.Procedural;

// Same-folder partial of DungeonPresetPrototype (CONTRIBUTING §3).
public sealed partial class DungeonPresetPrototype
{
    /// <summary>
    ///     A square of the preset, in its own tile coordinates (right and top excluded, as room packs), that no room pack
    ///         covers, kept free for a structural core (<c>KsCoreDunGen</c>). Its side is even, so it has a whole-tile
    ///         centre. The core follows the preset wherever <c>PrefabDunGen</c> turns it. Null: no hole.
    /// </summary>
    [DataField]
    public Box2i? KsCoreHole;
}
