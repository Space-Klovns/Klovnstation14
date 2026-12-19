using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Physics;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared._KS14.Flood;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private NodeContainerSystem _nodes = default!;
    [Dependency] private WeldableSystem _welding = default!;

    private bool CanEnterVent(EntityUid uid, EntityUid vent)
    {
        return TryComp<KsFloodFormComponent>(uid, out var form) && form.Form == FloodForm.Infector &&
               form.Host == null && !Buckle.IsBuckled(uid) && State.IsAlive(uid) &&
               !Containers.IsEntityOrParentInContainer(uid) && _blocker.CanInteract(uid, vent) &&
               Transform(vent).Anchored && !_welding.IsWelded(vent) &&
               _interaction.InRangeUnobstructed(uid, vent, 1.5f);
    }

    // Offer only outlets on the same physical pipe network. The verb is
    // regenerated on execution, but a weld or pipe edit can invalidate it.
    [SubscribeLocalEvent]
    private void OnVentVerbs(Entity<GasVentPumpComponent> vent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanEnterVent(user, vent.Owner) ||
            !_nodes.TryGetNode(vent.Owner, vent.Comp.Inlet, out PipeNode? pipe) ||
            pipe.NodeGroup is not { Remaking: false } network ||
            Transform(vent.Owner).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        foreach (var node in network.Nodes)
        {
            var exit = node.Owner;
            if (exit == vent.Owner || !HasComp<GasVentPumpComponent>(exit) || !Transform(exit).Anchored ||
                Transform(exit).GridUid != grid || _welding.IsWelded(exit))
                continue;

            var tile = MapSystem.TileIndicesFor(grid, map, Transform(exit).Coordinates);
            if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || _turf.IsSpace(floor) ||
                _turf.IsTileBlocked(floor, CollisionGroup.SmallMobMask))
                continue;

            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("ks-flood-vent", ("x", tile.X), ("y", tile.Y)),
                Act = () =>
                {
                    if (TerminatingOrDeleted(vent.Owner) || TerminatingOrDeleted(exit) ||
                        !CanEnterVent(user, vent.Owner) || _welding.IsWelded(exit) || network.Remaking ||
                        pipe.NodeGroup != network || node.NodeGroup != network || !Transform(exit).Anchored ||
                        Transform(exit).GridUid != grid || _turf.IsTileBlocked(floor, CollisionGroup.SmallMobMask))
                        return;

                    Transforms.SetCoordinates(user, Transform(exit).Coordinates);
                },
            });
        }
    }
}
