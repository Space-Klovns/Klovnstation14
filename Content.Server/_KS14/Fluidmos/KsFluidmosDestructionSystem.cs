using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Destructible;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     Spills what a pipe, canister or gas tank holds when it is destroyed (<see cref="KsFluidmosTileSystem.QueueSpill"/>).
/// </summary>
public sealed partial class KsFluidmosDestructionSystem : EntitySystem
{
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     Spills a pipe's share of its nets' fluid where it stood, on the next update, when damage destroys it outright.
    ///         Its nets remove the same share from themselves when they drop its nodes. Breaking it (a lesser blow) leaks
    ///         that share through <c>AtmosUnsafeUnanchorSystem.LeakGas</c> instead. Only destruction spills: a pipe
    ///         deleted any other way, by an admin say, takes its fluid with it, as it takes its gas.
    /// </summary>
    /// <remarks>
    ///     A uid and component rather than an <see cref="Entity{T}"/>: <see cref="DestructionEventArgs"/> is raised by
    ///         value, which only that form of handler takes.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnNodeContainerDestroyed(EntityUid uid, NodeContainerComponent component, DestructionEventArgs args)
    {
        foreach (var node in component.Nodes.Values)
        {
            if (node is not PipeNode { NodeGroup: IPipeNet { Air: { Fluid: { } fluid } air } } pipe || air.Volume <= 0f)
                continue;

            var share = fluid.Clone();
            share.Multiply(MathF.Min(pipe.Volume / air.Volume, 1f));
            _tileSystem.QueueSpill(Transform(uid).Coordinates, share, air.Temperature);
        }
    }

    /// <summary>
    ///     Spills a destroyed canister's fluid where it stood. Breaking one dumps its air through
    ///         <c>DumpCanisterBehavior</c>, but a hard enough blow skips that threshold and only destroys it, and only the
    ///         gas would otherwise reach the room. Only destruction spills: a canister deleted any other way, by an admin
    ///         say, takes its fluid with it, as it takes its gas. Portable scrubbers need nothing here, as their own
    ///         destruction handler already releases their fluid.
    /// </summary>
    /// <remarks>
    ///     A uid and component rather than an <see cref="Entity{T}"/>: <see cref="DestructionEventArgs"/> is raised by
    ///         value, which only that form of handler takes.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnCanisterDestroyed(EntityUid uid, Content.Shared.Atmos.Piping.Unary.Components.GasCanisterComponent component, DestructionEventArgs args)
    {
        SpillContainedFluid(uid, component.Air);
    }

    /// <summary>
    ///     Spills a destroyed gas tank's fluid, as <see cref="OnCanisterDestroyed"/> does a canister's.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGasTankDestroyed(EntityUid uid, Content.Shared.Atmos.Components.GasTankComponent component, DestructionEventArgs args)
    {
        SpillContainedFluid(uid, component.Air);
    }

    /// <summary>
    ///     Queues whatever fluid a broken container still holds to spill on its tile, carried or not. Nothing is spilled if
    ///         its grid or map is going too, as at round end.
    /// </summary>
    private void SpillContainedFluid(EntityUid containerUid, GasMixture? air)
    {
        if (air?.Fluid is not { IsEmpty: false } fluid)
            return;

        air.Fluid = null;
        var transformComponent = Transform(containerUid);
        if (TerminatingOrDeleted(transformComponent.MapUid) ||
            transformComponent.GridUid is { } gridUid && TerminatingOrDeleted(gridUid))
            return;

        _tileSystem.QueueSpill(_transformSystem.GetMoverCoordinates(containerUid, transformComponent), fluid, air.Temperature);
    }
}
