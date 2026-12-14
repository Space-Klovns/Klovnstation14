using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// A mapping marker that, once its map is initialised, replaces itself with one pipe piece for its own
/// <see cref="Set"/> and one for each of its <see cref="AdditionalSets"/>, each shaped and rotated to connect it to its
/// neighbours.
/// </summary>
/// <remarks>
/// Each set connects to neighbouring spawners' sets, and to existing entities with a pipe node pointing at it, as
/// <see cref="KsPipeJoinSystem"/> decides: same node group (from its shape prototypes) and layer, and a compatible
/// colour. So differently layered networks never cross, and two parallel runs on one layer stay apart if their colours
/// differ. Any family of pieces with an <c>IPipeNode</c> that face south at 0° works, gas pipes, plumbing ducts and
/// unary devices alike.
/// </remarks>
[RegisterComponent, Access(typeof(KsPipeShapeSpawnerSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsPipeShapeSpawnerComponent : Component
{
    /// <summary>
    /// The spawner's own piece, written as fields of the component itself. Its <see cref="KsPipeShapeSet.Prototypes"/>
    /// is required.
    /// </summary>
    [IncludeDataField]
    public KsPipeShapeSet Set = new();

    /// <summary>
    /// More pieces spawned on this tile, each on its own network, such as distro and waste together. Every set needs
    /// its own layer, so a spawner has at most as many sets as there are pipe layers; a set sharing an earlier one's
    /// layer is skipped.
    /// </summary>
    [DataField]
    public List<KsPipeShapeSet> AdditionalSets = new();
}

/// <summary>
/// One piece a <see cref="KsPipeShapeSpawnerComponent"/> spawns, and the network it joins.
/// </summary>
[DataDefinition, Access(typeof(KsPipeShapeSpawnerSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsPipeShapeSet
{
    /// <summary>
    /// The entity spawned for each shape, unrotated facing south as <see cref="PipeShapeHelpers.ToBaseDirection"/>
    /// describes. All must share one node group. A missing shape is stood in for by the smallest available one that
    /// covers it (see <see cref="KsPipeShapes.TryGetCoveringShape"/>); a <see cref="Terminal"/> set usually lists only
    /// <see cref="PipeShape.Half"/>. Null in an additional set takes the spawner's own.
    /// </summary>
    [DataField]
    public Dictionary<PipeShape, EntProtoId>? Prototypes;

    /// <summary>
    /// The pipe layer of the spawned piece. The shape prototype's layer alternative is spawned when it has one;
    /// otherwise its layer is set before it initialises.
    /// </summary>
    [DataField]
    public AtmosPipeLayer Layer = AtmosPipeLayer.Primary;

    /// <summary>
    /// The colour of the spawned piece, if it has an <c>AtmosPipeColor</c>. Null is neutral and leaves the
    /// prototype's colour.
    /// </summary>
    [DataField]
    public Color? Color;

    /// <summary>
    /// A unary device such as a vent: connects in exactly one direction, chosen deterministically, and never to
    /// another terminal set.
    /// </summary>
    [DataField]
    public bool Terminal;

    /// <summary>
    /// Grid-relative directions that are always connected, whatever lies there. A terminal takes the first of them
    /// (north, south, west, east).
    /// </summary>
    [DataField]
    public PipeDirection ForcedDirections = PipeDirection.None;
}
