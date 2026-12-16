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
        RefreshSourceBinding(entity);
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

        if (!TryGetBoundSource(entity, out var sourceUid, out var source))
        {
            RefreshSourceBinding(entity);
            if (!TryGetBoundSource(entity, out sourceUid, out source))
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

        if (!_solutionContainerSystem.TryGetSolution(sourceUid, source.SolutionName, out var sourceSolutionEntity, out var sourceSolution))
        {
            SetRunning(entity.Owner, false);
            return;
        }

        var toMove = UpdateTransfer(entity, args.dt);
        toMove = FixedPoint2.Min(toMove, sourceSolution.Volume);
        toMove = FixedPoint2.Min(toMove, buffer.AvailableVolume);
        if (toMove <= 0)
        {
            SetRunning(entity.Owner, false);
            return;
        }

        var split = _solutionContainerSystem.SplitSolution(sourceSolutionEntity.Value, toMove);
        if (split.Volume <= 0)
        {
            SetRunning(entity.Owner, false);
            return;
        }

        if (!_solutionContainerSystem.TryAddSolution(bufferEntity.Value, split))
        {
            // Capped exactly, so this should not happen; put it back rather than delete reagent.
            _solutionContainerSystem.TryAddSolution(sourceSolutionEntity.Value, split);
            SetRunning(entity.Owner, false);
            return;
        }

        SetRunning(entity.Owner, true);
    }

    private bool TryGetBoundSource(Entity<KsLiquidPumpComponent> entity, out EntityUid sourceUid, out KsLiquidPumpSourceComponent source)
    {
        sourceUid = EntityUid.Invalid;
        source = default!;
        if (entity.Comp.SourceUid is not { } bound || TerminatingOrDeleted(bound))
            return false;

        if (!TryComp<KsLiquidPumpSourceComponent>(bound, out var sourceComponent) || !Transform(bound).Anchored)
            return false;

        if (!IsValidSource(entity.Comp.SourceWhitelist, bound))
            return false;

        sourceUid = bound;
        source = sourceComponent;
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

    private void SetOnSource(EntityUid uid, bool onSource)
    {
        if (TryComp<AppearanceComponent>(uid, out var appearance))
            _appearanceSystem.SetData(uid, KsLiquidPumpVisuals.OnSource, onSource, appearance);
    }

    private void RefreshSourceBinding(Entity<KsLiquidPumpComponent> entity)
    {
        var pumpXform = Transform(entity.Owner);
        EntityUid? sourceUid = null;
        if (pumpXform.Anchored && TryFindSourceOnTile(entity.Owner, entity.Comp.SourceWhitelist, out var found))
            sourceUid = found;

        entity.Comp.SourceUid = sourceUid;
        SetOnSource(entity.Owner, sourceUid != null);
    }

    [SubscribeLocalEvent]
    private void OnAnchorChanged(Entity<KsLiquidPumpComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
        {
            SetRunning(entity.Owner, false);
            entity.Comp.SourceUid = null;
            SetOnSource(entity.Owner, false);
            return;
        }

        if (MetaData(entity.Owner).EntityLifeStage < EntityLifeStage.MapInitialized)
            return;

        RefreshSourceBinding(entity);
    }

    [SubscribeLocalEvent]
    private void OnSourceShutdown(Entity<KsLiquidPumpSourceComponent> entity, ref ComponentShutdown args)
    {
        DetachPumpsFromSource(entity.Owner);
    }

    private void DetachPumpsFromSource(EntityUid sourceUid)
    {
        var query = EntityQueryEnumerator<KsLiquidPumpComponent>();
        while (query.MoveNext(out var pumpUid, out var pump))
        {
            if (pump.SourceUid != sourceUid || TerminatingOrDeleted(pumpUid))
                continue;

            pump.SourceUid = null;
            SetOnSource(pumpUid, false);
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
