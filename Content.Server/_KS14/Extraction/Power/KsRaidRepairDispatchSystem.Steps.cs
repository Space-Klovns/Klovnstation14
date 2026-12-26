using Content.Server._KS14.NPC.Repair;
using Content.Server.Power.Components;
using Content.Shared._KS14.Power;
using Content.Shared.Power;
using Content.Shared.Wall;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Power;

// Which act a job needs next from a crew member, and where to stand for it.
public sealed partial class KsRaidRepairDispatchSystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;

    [Dependency] private EntityQuery<ApcComponent> _apcQuery = default!;
    [Dependency] private EntityQuery<CableComponent> _cableQuery = default!;
    [Dependency] private EntityQuery<KsNpcRepairCrewComponent> _crewQuery = default!;
    [Dependency] private EntityQuery<KsPowerSwitchComponent> _switchQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    [SubscribeLocalEvent]
    private void OnGetNextStep(Entity<KsRaidRepairJobComponent> entity, ref KsNpcRepairGetNextStepEvent args)
    {
        if (entity.Comp.RaidMap is { } raidMapUid &&
            _crewQuery.TryComp(entity, out var crewComponent) &&
            TryGetNextStep((entity.Owner, crewComponent), raidMapUid, entity.Comp.District, out var step))
            args.Step = step;
    }

    /// <summary>
    ///     The next act of the job of <paramref name="district"/>, or of the generator's if null. Nothing feeds the strips
    ///         without a generator that is on, so only its own job has anything to do until it is.
    /// </summary>
    private bool TryGetNextStep(Entity<KsNpcRepairCrewComponent> crew, EntityUid raidMapUid, int? district, out KsRepairStep step)
    {
        step = default;
        if (!TryGetWorkableGenerator(raidMapUid, out var generatorUid))
            return false;

        if (district is not { } number)
        {
            if (!IsSwitchedOff(generatorUid))
                return false;

            step = new KsRepairStep(KsRepairStepKind.Switch, generatorUid, GetWorkCoordinates(generatorUid));
            return true;
        }

        return !IsSwitchedOff(generatorUid) &&
            _gridQuery.TryComp(raidMapUid, out var gridComponent) &&
            gridComponent.Strips.TryGetValue(number, out var strip) &&
            TryGetStripStep(crew, strip, out step);
    }

    private bool TryGetStripStep(Entity<KsNpcRepairCrewComponent> crew, KsRaidStrip strip, out KsRepairStep step)
    {
        if (IsStanding(strip.Relay) && IsSwitchedOff(strip.Relay))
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

    private bool IsSwitchedOff(EntityUid machineUid)
    {
        return _switchQuery.TryComp(machineUid, out var switchComponent) && !switchComponent.On;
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
            !_repairCrewSystem.TryFindCable(crew, out _))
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
}
