using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// A mapping marker that, once its map is initialised, replaces itself with the pipe piece whose shape and rotation
/// connect it to its neighbours.
/// </summary>
/// <remarks>
/// It connects to neighbouring spawners, and to existing entities with a pipe node pointing at it, as
/// <see cref="KsPipeJoinSystem"/> decides: same node group (from its shape prototypes) and <see cref="Layer"/>, and a
/// compatible colour. So differently layered networks never cross, and two parallel runs on one layer stay apart if
/// their colours differ. Any family of pieces with an <c>IPipeNode</c> that face south at 0° works, gas pipes,
/// plumbing ducts and unary devices alike.
/// </remarks>
[RegisterComponent, Access(typeof(KsPipeShapeSpawnerSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsPipeShapeSpawnerComponent : Component
{
    /// <summary>
    /// The entity spawned for each shape, unrotated facing south as <see cref="PipeShapeHelpers.ToBaseDirection"/>
    /// describes. All must share one node group. A missing shape is stood in for by the smallest available one that
    /// covers it (see <see cref="KsPipeShapes.TryGetCoveringShape"/>); a <see cref="Terminal"/> spawner usually lists
    /// only <see cref="PipeShape.Half"/>.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<PipeShape, EntProtoId> Prototypes = new();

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
    /// another terminal spawner.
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
