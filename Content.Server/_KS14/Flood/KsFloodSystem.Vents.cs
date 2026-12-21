using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.DoAfter;
using Content.Shared.Physics;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared._KS14.Flood;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private NodeContainerSystem _nodes = default!;
    [Dependency] private WeldableSystem _welding = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;

    private bool IsOpenVent(EntityUid vent)
        => !TerminatingOrDeleted(vent) && !EntityManager.IsQueuedForDeletion(vent) &&
           HasComp<GasVentPumpComponent>(vent) && Transform(vent).Anchored && !_welding.IsWelded(vent);

    private bool CanEnterVent(EntityUid uid, EntityUid vent)
    {
        return IsOpenVent(vent) && !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
               TryComp<KsFloodFormComponent>(uid, out var form) && form.Form == FloodForm.Infector &&
               form.Host == null && !Buckle.IsBuckled(uid) && State.IsAlive(uid) &&
               !Containers.IsEntityOrParentInContainer(uid) && _blocker.CanInteract(uid, vent) &&
               _interaction.InRangeUnobstructed(uid, vent, 1.5f);
    }

    private bool TryGetVentExit(EntityUid entry, EntityUid exit, out EntityCoordinates destination)
    {
        destination = default;
        if (entry == exit || !IsOpenVent(entry) || !IsOpenVent(exit) ||
            !TryComp<GasVentPumpComponent>(entry, out var inlet) ||
            !TryComp<GasVentPumpComponent>(exit, out var outlet) ||
            !_nodes.TryGetNode(entry, inlet.Inlet, out PipeNode? pipe) ||
            !_nodes.TryGetNode(exit, outlet.Inlet, out PipeNode? exitPipe) ||
            pipe.NodeGroup is not { Remaking: false } network || exitPipe.NodeGroup != network ||
            Transform(entry).GridUid is not { } grid || Transform(exit).GridUid != grid ||
            !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = MapSystem.TileIndicesFor(grid, map, Transform(exit).Coordinates);
        if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty ||
            _turf.IsSpace(floor) || _turf.IsTileBlocked(floor, CollisionGroup.SmallMobMask))
            return false;

        destination = MapSystem.GridTileToLocal(grid, map, tile);
        return true;
    }

    // Offer only outlets on the same live pipe network. The server owns both
    // the topology check and the final movement; clients see the normal do-after progress.
    [SubscribeLocalEvent]
    private void OnVentVerbs(Entity<GasVentPumpComponent> vent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanEnterVent(user, vent.Owner) ||
            !_nodes.TryGetNode(vent.Owner, vent.Comp.Inlet, out PipeNode? pipe) ||
            pipe.NodeGroup is not { Remaking: false } network ||
            Transform(vent.Owner).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var shown = new HashSet<EntityUid>();
        foreach (var node in network.Nodes)
        {
            var exit = node.Owner;
            if (!shown.Add(exit) || !TryGetVentExit(vent.Owner, exit, out var destination))
                continue;

            var tile = MapSystem.TileIndicesFor(grid, map, destination);
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("ks-flood-vent", ("x", tile.X), ("y", tile.Y)),
                Act = () => TryStartVentTravel(user, vent.Owner, exit),
            });
        }
    }

    // Remain at the entrance during the short transit. Moving or taking damage
    // interrupts it, and another vent request cannot produce a second teleport.
    internal bool TryStartVentTravel(EntityUid user, EntityUid entry, EntityUid exit)
    {
        if (!CanEnterVent(user, entry) || !TryGetVentExit(entry, exit, out _))
            return false;

        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, 2f,
            new KsFloodVentTravelDoAfterEvent(GetNetEntity(exit)), user, target: entry)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = true,
            CancelDuplicate = false,
            DuplicateCondition = DuplicateConditions.SameEvent,
        });
    }

    [SubscribeLocalEvent]
    private void OnVentTravel(Entity<KsFloodFormComponent> ent, ref KsFloodVentTravelDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.User != ent.Owner || args.Target is not { } entry ||
            !TryGetEntity(args.Exit, out var exit) || !CanEnterVent(ent.Owner, entry) ||
            !TryGetVentExit(entry, exit.Value, out var destination))
            return;

        args.Handled = true;
        Transforms.SetCoordinates(ent.Owner, destination);
    }
}
