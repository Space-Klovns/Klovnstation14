using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.NPC.Repair;
using Content.Shared._KS14.Power;
using Content.Shared.DoAfter;
using Content.Shared.Inventory;
using Content.Shared.Power;
using Content.Shared.Stacks;
using Content.Shared.Wall;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.NPC.Repair;

// The acts of a repair: which one is next, and doing it.
public sealed partial class KsNpcRepairCrewSystem
{
    [Dependency] private ApcSystem _apcSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedStackSystem _stackSystem = default!;
    [Dependency] private KsPowerSwitchSystem _powerSwitchSystem = default!;

    [Dependency] private EntityQuery<ApcComponent> _apcQuery = default!;
    [Dependency] private EntityQuery<CableComponent> _cableQuery = default!;
    [Dependency] private EntityQuery<CablePlacerComponent> _cablePlacerQuery = default!;
    [Dependency] private EntityQuery<KsPowerSwitchComponent> _switchQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    /// <summary>
    ///     The act <paramref name="entity"/> does next on its job's strip, and where it is: false without a job, or with
    ///         nothing left it can do. Reads only, so planning may ask.
    /// </summary>
    public bool TryGetNextStep(Entity<KsNpcRepairCrewComponent?> entity, out KsRepairStep step)
    {
        step = default;
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            !TryGetJobStrip((entity.Owner, entity.Comp), out var strip))
            return false;

        return TryGetNextStep((entity.Owner, entity.Comp), strip, out step);
    }

    private bool TryGetNextStep(Entity<KsNpcRepairCrewComponent> crew, KsRaidStrip strip, out KsRepairStep step)
    {
        if (IsStanding(strip.Relay) && _switchQuery.TryComp(strip.Relay, out var switchComponent) && !switchComponent.On)
        {
            step = new KsRepairStep(KsRepairStepKind.Switch, strip.Relay, GetWorkCoordinates(strip.Relay));
            return true;
        }

        if (IsStanding(strip.Apc) && _apcQuery.TryComp(strip.Apc, out var apcComponent) && !apcComponent.MainBreakerEnabled)
        {
            step = new KsRepairStep(KsRepairStepKind.Breaker, strip.Apc, GetWorkCoordinates(strip.Apc));
            return true;
        }

        return TryGetMend(crew, strip, out step);
    }

    /// <summary>
    ///     Where to walk to work <paramref name="machineUid"/>: the machine itself, or, for a wall mount (inside its wall, which
    ///         nobody can stand at), the floor in front of it, the way its mount faces.
    /// </summary>
    private EntityCoordinates GetWorkCoordinates(EntityUid machineUid)
    {
        var coordinates = Transform(machineUid).Coordinates;
        if (!_wallMountQuery.TryComp(machineUid, out var wallMountComponent))
            return coordinates;

        var facing = wallMountComponent.Direction + _transformSystem.GetWorldRotation(machineUid);
        return coordinates.Offset(facing.ToWorldVec());
    }

    /// <summary>
    ///     A machine that can still be worked: not gone, and bolted down.
    /// </summary>
    private bool IsStanding(EntityUid machineUid)
    {
        return !TerminatingOrDeleted(machineUid) && Transform(machineUid).Anchored;
    }

    /// <summary>
    ///     The lead tile is bare of cable, the substation it feeds still stands, and the crew member has the cable to mend it.
    /// </summary>
    private bool TryGetMend(Entity<KsNpcRepairCrewComponent> crew, KsRaidStrip strip, out KsRepairStep step)
    {
        step = default;
        if (strip.LeadTile is not { } leadTile ||
            !IsStanding(strip.Substation) ||
            Transform(strip.Substation).GridUid is not { } gridUid ||
            !_mapGridQuery.TryComp(gridUid, out var gridComponent) ||
            IsLeadWired((gridUid, gridComponent), leadTile) ||
            !TryFindCable(crew, out _))
            return false;

        step = new KsRepairStep(KsRepairStepKind.Mend, strip.Substation, _mapSystem.GridTileToLocal(gridUid, gridComponent, leadTile));
        return true;
    }

    private bool IsLeadWired(Entity<MapGridComponent> grid, Vector2i leadTile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, leadTile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.HighVoltage)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     A coil of the crew member's cable stack anywhere on it: in a hand, worn, or inside something worn.
    /// </summary>
    private bool TryFindCable(Entity<KsNpcRepairCrewComponent> crew, out Entity<StackComponent> cable)
    {
        cable = default;
        foreach (var itemUid in _inventorySystem.GetHandOrInventoryEntities((crew.Owner, null, CompOrNull<InventoryComponent>(crew.Owner))))
        {
            if (TryFindCableIn(itemUid, crew.Comp.CableStack.Id, 0, out cable))
                return true;
        }

        return false;
    }

    private bool TryFindCableIn(EntityUid itemUid, string stackType, int depth, out Entity<StackComponent> cable)
    {
        cable = default;
        if (_stackQuery.TryComp(itemUid, out var stackComponent) && stackComponent.StackTypeId.Id == stackType && stackComponent.Count > 0)
        {
            cable = (itemUid, stackComponent);
            return true;
        }

        if (depth >= 3)
            return false;

        foreach (var container in _containerSystem.GetAllContainers(itemUid))
        {
            foreach (var containedUid in container.ContainedEntities)
            {
                if (TryFindCableIn(containedUid, stackType, depth + 1, out cable))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Starts the next act as a do-after, if the crew member is in reach of it. Called by the operator as its task begins.
    /// </summary>
    public void BeginStep(Entity<KsNpcRepairCrewComponent?> entity)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        entity.Comp.StepState = KsRepairStepState.Broken;
        var crew = (entity.Owner, entity.Comp);
        if (!TryGetNextStep(entity, out var step) ||
            !IsInReach(crew, step) ||
            !_doAfterSystem.TryStartDoAfter(GetDoAfterArgs(crew, step), out var doAfterId))
            return;

        entity.Comp.ActiveKind = step.Kind;
        entity.Comp.StepDoAfter = doAfterId;
        entity.Comp.StepState = KsRepairStepState.Running;
        _audioSystem.PlayPvs(entity.Comp.WorkSound, entity.Owner);
    }

    private bool IsInReach(Entity<KsNpcRepairCrewComponent> crew, KsRepairStep step)
    {
        var ownPosition = _transformSystem.GetMapCoordinates(crew.Owner);
        var stepPosition = _transformSystem.ToMapCoordinates(step.Coordinates);
        return ownPosition.MapId == stepPosition.MapId &&
            (ownPosition.Position - stepPosition.Position).Length() <= crew.Comp.ReachRange;
    }

    private DoAfterArgs GetDoAfterArgs(Entity<KsNpcRepairCrewComponent> crew, KsRepairStep step)
    {
        var delay = step.Kind switch
        {
            KsRepairStepKind.Switch => crew.Comp.SwitchDelay,
            KsRepairStepKind.Breaker => crew.Comp.BreakerDelay,
            _ => crew.Comp.MendDelay,
        };

        // No range check of the do-after's own: it asks for a ray clear of walls, and a wall-mounted APC or relay is behind one
        // (the do-after is refused or broken at once). The walk to within reach, and not moving, are what keep the act in place.
        return new DoAfterArgs(EntityManager, crew.Owner, delay, new KsRepairStepDoAfterEvent(), crew.Owner, target: step.Target)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            DistanceThreshold = null,
        };
    }

    /// <summary>
    ///     Stops the act in progress, if there is one (the task was dropped: a fight, a replan onto something else).
    /// </summary>
    public void AbandonStep(Entity<KsNpcRepairCrewComponent?> entity)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        if (entity.Comp.StepDoAfter is { } doAfterId)
            _doAfterSystem.Cancel(doAfterId);

        entity.Comp.StepDoAfter = null;
        entity.Comp.ActiveKind = null;
        entity.Comp.StepState = KsRepairStepState.None;
    }

    [SubscribeLocalEvent]
    private void OnStepDone(Entity<KsNpcRepairCrewComponent> entity, ref KsRepairStepDoAfterEvent args)
    {
        // The end of an act that was abandoned arrives late, and may find the next act already begun: not its to settle.
        if (entity.Comp.StepDoAfter != args.DoAfter.Id)
            return;

        var kind = entity.Comp.ActiveKind;
        entity.Comp.StepDoAfter = null;
        entity.Comp.ActiveKind = null;

        if (args.Cancelled || args.Handled || kind is null)
        {
            entity.Comp.StepState = KsRepairStepState.Broken;
            return;
        }

        args.Handled = true;

        // The world may have changed in the delay: do what is needed now, and only if it is still the act it began.
        var done = TryGetNextStep(entity.AsNullable(), out var step) && step.Kind == kind && PerformStep(entity, step);

        // Nothing left to do: the job is over, and the act it ended on stands as done.
        if (!TryGetNextStep(entity.AsNullable(), out _))
            EndJob(entity);

        entity.Comp.StepState = done ? KsRepairStepState.Done : KsRepairStepState.Broken;
    }

    private bool PerformStep(Entity<KsNpcRepairCrewComponent> crew, KsRepairStep step)
    {
        switch (step.Kind)
        {
            case KsRepairStepKind.Switch:
                _powerSwitchSystem.SetOn(step.Target, true, crew.Owner);
                return true;
            case KsRepairStepKind.Breaker:
                return _apcSystem.SetMainBreaker(step.Target, true);
            default:
                return MendLead(crew, step);
        }
    }

    /// <summary>
    ///     Lays a cable on the lead tile from the coil it carries, as a coil laid by hand does.
    /// </summary>
    private bool MendLead(Entity<KsNpcRepairCrewComponent> crew, KsRepairStep step)
    {
        if (!TryFindCable(crew, out var cable) ||
            !_cablePlacerQuery.TryComp(cable.Owner, out var placerComponent) ||
            !_stackSystem.TryUse(cable.AsNullable(), 1))
            return false;

        Spawn(placerComponent.CablePrototypeId, step.Coordinates);
        _audioSystem.PlayPvs(crew.Comp.MendSound, crew.Owner);
        return true;
    }
}
