using Content.Shared._KS14.Procedural;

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

    /// <summary>
    ///     The belt's outer square, in preset tiles (right and top excluded): the belt is this square less
    ///         <see cref="KsCoreHole"/>, which it must hold. Turned with the preset, as the hole is. Null: no belt, no
    ///         sectors, no gates (<c>KsSectorDunGen</c> does nothing).
    /// </summary>
    [DataField]
    public Box2i? KsBelt;

    /// <summary>
    ///     Whether the ring outside the belt is cut into four sectors by the two axes through the hole's centre.
    /// </summary>
    [DataField]
    public bool KsSectors;

    /// <summary>
    ///     Where gate rooms may go, in preset tiles. Ignored without <see cref="KsBelt"/>. Checked by
    ///         <see cref="KsDungeonSectors.Validate"/>.
    /// </summary>
    [DataField]
    public List<KsPresetGateSlot> KsGates = new();
}
