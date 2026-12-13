using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Piping.Shaping;

/// <summary>
/// A mapping marker that, when its map initialises, replaces itself with the pipe piece whose shape and rotation
/// connect it to its neighbours, then deletes itself.
/// </summary>
/// <remarks>
/// <para>
/// It connects to neighbouring spawners, and to existing pipes and devices with a pipe node pointing at it, that
/// share its node group (from its shape prototypes) and <see cref="Layer"/>, with a colour
/// <see cref="KsPipeJoinSystem.ColorsCompatible"/> accepts.
/// So differently layered networks never cross, and two parallel runs on one layer stay apart if their colours differ.
/// </para>
/// <para>
/// Nothing here is atmos-specific beyond pipe layers: any family of <c>PipeNode</c> pieces that face south at 0°
/// (gas pipes, plumbing ducts, unary devices) works from YAML alone.
/// </para>
/// </remarks>
[RegisterComponent, Access(typeof(KsPipeShapeSpawnerSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsPipeShapeSpawnerComponent : Component
{
    /// <summary>
    /// The entity spawned for each shape, unrotated facing south as <see cref="PipeShapeHelpers.ToBaseDirection"/>
    /// describes. A <see cref="Terminal"/> spawner only needs <see cref="PipeShape.Half"/>; any other spawner needs
    /// every shape.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<PipeShape, EntProtoId> Prototypes = new();

    /// <summary>
    /// The pipe layer of the spawned piece. The shape prototype's layer alternative is spawned when it has one;
    /// otherwise its layer is set after spawning.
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
    /// A unary device such as a vent: spawns <see cref="PipeShape.Half"/> facing exactly one neighbour, chosen
    /// deterministically, and never connects to another terminal.
    /// </summary>
    [DataField]
    public bool Terminal;

    /// <summary>
    /// Grid-relative directions that are always connected, whatever lies there.
    /// </summary>
    [DataField]
    public PipeDirection ForcedDirections = PipeDirection.None;

    /// <summary>
    /// Whether to also connect to existing pipes and devices, as <see cref="KsPipeJoinSystem.CanJoin"/> decides.
    /// </summary>
    [DataField]
    public bool ConnectToPipes = true;
}
