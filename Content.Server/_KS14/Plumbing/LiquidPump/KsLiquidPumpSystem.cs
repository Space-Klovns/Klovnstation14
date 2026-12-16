using Content.Server._Starlight.Plumbing.Components;
using Content.Shared._KS14.Plumbing.LiquidPump;
using Content.Shared._Starlight.Plumbing;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.Server._KS14.Plumbing.LiquidPump;

public sealed partial class KsLiquidPumpSystem : KsSharedLiquidPumpSystem
{
    [Dependency] private SharedSolutionContainerSystem _solutionContainerSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsLiquidPumpComponent> entity, ref MapInitEvent args)
    {
        RefreshGeyserBinding(entity);
        SetRunning(entity.Owner, false);
    }

    [SubscribeLocalEvent]
    private void OnDeviceUpdate(Entity<KsLiquidPumpComponent> entity, ref PlumbingDeviceUpdateEvent args)
    {
        var pumpXform = Transform(entity.Owner);
        if (!pumpXform.Anchored)
        {
            SetRunning(entity.Owner, false);
            return;
        }

        if (!TryGetBoundGeyser(entity, out var geyserUid, out var geyser))
        {
            RefreshGeyserBinding(entity);
            if (!TryGetBoundGeyser(entity, out geyserUid, out geyser))
            {
                SetRunning(entity.Owner, false);
                return;
            }
        }

        Entity<SolutionComponent>? bufferEntity = null;
        if (!_solutionContainerSystem.ResolveSolution(entity.Owner, entity.Comp.BufferSolutionName, ref bufferEntity, out var buffer))
        {
            SetRunning(entity.Owner, false);
            return;
        }

        if (!_solutionContainerSystem.TryGetSolution(geyserUid, geyser.SolutionName, out var geyserSolutionEntity, out var geyserSolution))
        {
            SetRunning(entity.Owner, false);
            return;
        }

        var toMove = UpdateTransfer(entity, args.dt);
        toMove = FixedPoint2.Min(toMove, geyserSolution.Volume);
        toMove = FixedPoint2.Min(toMove, buffer.AvailableVolume);
        if (toMove <= 0)
        {
            SetRunning(entity.Owner, false);
            return;
        }

        var split = _solutionContainerSystem.SplitSolution(geyserSolutionEntity.Value, toMove);
        if (split.Volume <= 0)
        {
            SetRunning(entity.Owner, false);
            return;
        }

        if (!_solutionContainerSystem.TryAddSolution(bufferEntity.Value, split))
        {
            // Capped exactly, so this should not happen; put it back rather than delete reagent.
            _solutionContainerSystem.TryAddSolution(geyserSolutionEntity.Value, split);
            SetRunning(entity.Owner, false);
            return;
        }

        SetRunning(entity.Owner, true);
    }

    private bool TryGetBoundGeyser(Entity<KsLiquidPumpComponent> entity, out EntityUid geyserUid, out KsGeyserComponent geyser)
    {
        geyserUid = EntityUid.Invalid;
        geyser = default!;
        if (entity.Comp.GeyserUid is not { } bound || TerminatingOrDeleted(bound))
            return false;

        if (!TryComp<KsGeyserComponent>(bound, out var geyserComponent) || !Transform(bound).Anchored)
            return false;

        geyserUid = bound;
        geyser = geyserComponent;
        return true;
    }

    private static FixedPoint2 UpdateTransfer(Entity<KsLiquidPumpComponent> entity, float deltaTime)
    {
        var toAdd = (float) entity.Comp.TransferRate * deltaTime + entity.Comp.RemainingToTransfer;
        var toAddFp2 = FixedPoint2.New(toAdd);

        var remainder = (float) (toAdd - toAddFp2);
        if (remainder > 0)
            entity.Comp.RemainingToTransfer = remainder;

        return toAddFp2;
    }

    private void SetRunning(EntityUid uid, bool running)
    {
        if (TryComp<AppearanceComponent>(uid, out var appearance))
            _appearanceSystem.SetData(uid, PlumbingVisuals.Running, running, appearance);
    }

    private void SetOnGeyser(EntityUid uid, bool onGeyser)
    {
        if (TryComp<AppearanceComponent>(uid, out var appearance))
            _appearanceSystem.SetData(uid, KsLiquidPumpVisuals.OnGeyser, onGeyser, appearance);
    }

    private void RefreshGeyserBinding(Entity<KsLiquidPumpComponent> entity)
    {
        var pumpXform = Transform(entity.Owner);
        EntityUid? geyserUid = null;
        if (pumpXform.Anchored && TryFindGeyserOnTile(entity.Owner, out var found))
            geyserUid = found;

        entity.Comp.GeyserUid = geyserUid;
        SetOnGeyser(entity.Owner, geyserUid != null);
    }

    [SubscribeLocalEvent]
    private void OnAnchorChanged(Entity<KsLiquidPumpComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
        {
            SetRunning(entity.Owner, false);
            entity.Comp.GeyserUid = null;
            SetOnGeyser(entity.Owner, false);
            return;
        }

        if (MetaData(entity.Owner).EntityLifeStage < EntityLifeStage.MapInitialized)
            return;

        RefreshGeyserBinding(entity);
    }

    [SubscribeLocalEvent]
    private void OnGeyserShutdown(Entity<KsGeyserComponent> entity, ref ComponentShutdown args)
    {
        DetachPumpsFromGeyser(entity.Owner);
    }

    private void DetachPumpsFromGeyser(EntityUid geyserUid)
    {
        var query = EntityQueryEnumerator<KsLiquidPumpComponent>();
        while (query.MoveNext(out var pumpUid, out var pump))
        {
            if (pump.GeyserUid != geyserUid || TerminatingOrDeleted(pumpUid))
                continue;

            pump.GeyserUid = null;
            SetOnGeyser(pumpUid, false);
            SetRunning(pumpUid, false);

            var pumpXform = Transform(pumpUid);
            if (pumpXform.GridUid is { } gridUid && TerminatingOrDeleted(gridUid))
                continue;

            if (pumpXform.MapUid is { } mapUid && TerminatingOrDeleted(mapUid))
                continue;

            if (pumpXform.Anchored)
                _transformSystem.Unanchor(pumpUid, pumpXform);
        }
    }
}
