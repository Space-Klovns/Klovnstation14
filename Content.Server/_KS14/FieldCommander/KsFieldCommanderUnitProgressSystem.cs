using Content.Server._KS14.NPC;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server._KS14.SupplyPod.Passengers;
using Content.Server._KS14.WeldedParts;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Buckle;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.FieldCommander;

/// <summary>
///     Measures whether a field commander's unit is getting anywhere: how near it comes to where it is going, whether it
///         has a reason to stand still, and whether its steering gave up. What is done about one that is not is up to
///         <see cref="KsFieldCommanderRuleSystem"/>.
/// </summary>
public sealed partial class KsFieldCommanderUnitProgressSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private NPCSteeringSystem _npcSteeringSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private KsWeldedPartsSystem _weldedPartsSystem = default!;
    [Dependency] private EntityQuery<NPCSteeringComponent> _steeringQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;
    [Dependency] private EntityQuery<KsFieldCommanderUnitComponent> _unitQuery = default!;

    /// <summary>
    ///     How much further than the range its last move ended in a unit may stand and still be there, in tiles: the
    ///         range is measured to the edge of what it was going to, and squadmates push.
    /// </summary>
    private const float ArrivedRangeSlack = 1f;

    /// <summary>
    ///     Set while this system throws a unit's steering away itself, so that is not taken for its steering giving up.
    /// </summary>
    private bool _droppingSteering;

    /// <summary>
    ///     Forgets a unit's progress: it starts counting afresh from here.
    /// </summary>
    public void Reset(KsFieldCommanderUnitComponent unitComponent)
    {
        MarkProgress(unitComponent);
        unitComponent.BestDistance = float.MaxValue;
        unitComponent.GoalCoordinates = null;
        unitComponent.CheckedCoordinates = null;
    }

    /// <summary>
    ///     It got somewhere just now: whatever recovery it was in is over.
    /// </summary>
    private void MarkProgress(KsFieldCommanderUnitComponent unitComponent)
    {
        unitComponent.LastProgressTime = _gameTiming.CurTime;
        unitComponent.StuckStage = KsFieldCommanderStuckStage.None;
        unitComponent.StuckReason = KsFieldCommanderStuckReason.None;
        unitComponent.NudgeHeldSince = null;
        unitComponent.NoPathAt = null;
        unitComponent.HeldBackLogged = false;
    }

    /// <summary>
    ///     Measures how far a unit has got since the last check, and keeps that for the next one.
    /// </summary>
    /// <param name="position">Where the unit is.</param>
    /// <param name="defenders">Where every living defender is.</param>
    /// <param name="goal">Where the unit is going.</param>
    /// <returns>Whether it is getting on: nearer than before, there already, or with a reason to stand where it is.</returns>
    public bool UpdateProgress(KsFieldCommanderRuleComponent component,
        Entity<KsFieldCommanderUnitComponent> unit,
        MapCoordinates position,
        List<MapCoordinates> defenders,
        out MapCoordinates goal)
    {
        var unitComponent = unit.Comp;
        goal = default;

        if (IsExcused(component, unit, position, defenders, _gameTiming.CurTime) ||
            !TryGetGoal(unit, out goal))
        {
            Reset(unitComponent);
            return true;
        }

        var distance = goal.MapId == position.MapId ? (goal.Position - position.Position).Length() : float.MaxValue;

        // Got there: whatever it does there, it is not stuck.
        if (distance <= GetArrivedDistance(component, unitComponent, _steeringQuery.CompOrNull(unit), goal))
        {
            Reset(unitComponent);
            unitComponent.GoalCoordinates = goal;
            unitComponent.BestDistance = distance;
            unitComponent.CheckedCoordinates = position;
            return true;
        }

        bool progressed;
        if (unitComponent.GoalCoordinates is not { } oldGoal || !KsFieldCommanderRuleSystem.IsWithin(oldGoal, goal, component.StuckProgressDistance))
        {
            // Going somewhere new: nothing to measure against yet, so getting anywhere at all counts.
            progressed = unitComponent.CheckedCoordinates is not { } oldPosition ||
                         !KsFieldCommanderRuleSystem.IsWithin(oldPosition, position, component.StuckProgressDistance);
            unitComponent.GoalCoordinates = goal;
            unitComponent.BestDistance = distance;
        }
        else
        {
            progressed = distance <= unitComponent.BestDistance - component.StuckProgressDistance;
            unitComponent.BestDistance = MathF.Min(unitComponent.BestDistance, distance);
        }

        unitComponent.CheckedCoordinates = position;

        if (progressed)
            MarkProgress(unitComponent);

        return progressed;
    }

    /// <summary>
    ///     Whether a unit's steering has given up on finding a path since this was last asked. Its move has usually failed
    ///         and taken the steering with it by now, so the failure kept since counts the same.
    /// </summary>
    public bool TakePathFailure(Entity<KsFieldCommanderUnitComponent> unit)
    {
        var failed = unit.Comp.NoPathAt != null ||
                     _steeringQuery.TryComp(unit, out var steeringComponent) && HasGivenUp(steeringComponent);
        unit.Comp.NoPathAt = null;
        return failed;
    }

    private static bool HasGivenUp(NPCSteeringComponent steeringComponent)
    {
        return steeringComponent.Status == SteeringStatus.NoPath ||
               steeringComponent.FailedPathCount >= NPCSteeringComponent.FailedPathLimit;
    }

    /// <summary>
    ///     Its steering is going, which is how a move that found no path ends (the move fails, and its shutdown throws the
    ///         steering away): keep that for the next check, and where a move that got within range ended.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSteeringRemove(Entity<NPCSteeringComponent> entity, ref ComponentRemove args)
    {
        if (_droppingSteering ||
            !_unitQuery.TryComp(entity, out var unitComponent) ||
            TerminatingOrDeleted(entity))
            return;

        var steeringComponent = entity.Comp;
        if (HasGivenUp(steeringComponent))
        {
            unitComponent.NoPathAt = _gameTiming.CurTime;
            return;
        }

        if (steeringComponent.Status == SteeringStatus.InRange && steeringComponent.Coordinates.IsValid(EntityManager))
        {
            unitComponent.ArrivedCoordinates = _transformSystem.ToMapCoordinates(steeringComponent.Coordinates);
            unitComponent.ArrivedRange = steeringComponent.Range;
        }
    }

    /// <summary>
    ///     Throws a unit's steering away, without that counting as its steering giving up.
    /// </summary>
    public void DropSteering(EntityUid unitUid)
    {
        _droppingSteering = true;
        try
        {
            _npcSteeringSystem.Unregister(unitUid);
        }
        finally
        {
            _droppingSteering = false;
        }
    }

    /// <summary>
    ///     How near <paramref name="goal"/> a unit has to be to have got there: the rule's distance, or further when the
    ///         move it is on, or the one that took it there, only had to get within a longer range.
    /// </summary>
    private float GetArrivedDistance(KsFieldCommanderRuleComponent component,
        KsFieldCommanderUnitComponent unitComponent,
        NPCSteeringComponent? steeringComponent,
        MapCoordinates goal)
    {
        var arrived = component.StuckArrivedDistance;

        if (steeringComponent != null)
            arrived = MathF.Max(arrived, steeringComponent.Range + ArrivedRangeSlack);
        else if (unitComponent.ArrivedCoordinates is { } arrivedCoordinates &&
                 KsFieldCommanderRuleSystem.IsWithin(arrivedCoordinates, goal, component.StuckProgressDistance))
            arrived = MathF.Max(arrived, unitComponent.ArrivedRange + ArrivedRangeSlack);

        return arrived;
    }

    /// <summary>
    ///     Whether a unit has a reason to stand where it is: still in its pod, inside something or buckled in, in a
    ///         fight, just hurt, or holding still on purpose. Never nudged or taken off the field from inside something,
    ///         which would pull it out.
    /// </summary>
    private bool IsExcused(KsFieldCommanderRuleComponent component,
        Entity<KsFieldCommanderUnitComponent> unit,
        MapCoordinates position,
        List<MapCoordinates> defenders,
        TimeSpan curTime)
    {
        if (unit.Comp.LastDamagedTime is { } damagedTime && curTime - damagedTime < component.StuckDamageGrace)
            return true;

        if (IsHoldingStill(unit))
            return true;

        if (HasComp<KsSupplyPodPassengerComponent>(unit) ||
            _npcPerceptionSystem.InCombatContact(unit.Owner) ||
            IsWeldedGunEngaging(component, unit.Owner, curTime))
            return true;

        // Units with no perception of their own (a borg) are in a fight when a defender is close and in sight.
        foreach (var defender in defenders)
        {
            if (KsFieldCommanderRuleSystem.IsWithin(defender, position, component.StuckContactRange) &&
                _npcLineOfSightSystem.InLineOfSight(defender, position, component.StuckContactRange))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a gun welded onto the unit (a tank's turret, the part that sees and shoots, where the hull is the unit) has
    ///         a target in sight or fired within <see cref="KsFieldCommanderRuleComponent.StuckDamageGrace"/>: a tank holding
    ///         where it fights from, whatever the distance, is doing its job.
    /// </summary>
    private bool IsWeldedGunEngaging(KsFieldCommanderRuleComponent component, EntityUid unitUid, TimeSpan curTime)
    {
        foreach (var partUid in _weldedPartsSystem.GetParts(unitUid))
        {
            if (TryComp<NPCRangedCombatComponent>(partUid, out var rangedCombatComponent) && rangedCombatComponent.TargetInLOS)
                return true;

            if (TryComp<GunComponent>(partUid, out var gunComponent) &&
                gunComponent.NextFire > TimeSpan.Zero &&
                gunComponent.NextFire > curTime - component.StuckDamageGrace)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Inside something (a locker it hid in), buckled in, or holding still on purpose (playing dead, holding a spot on
    ///         a hunt), as whatever system told it to stay says.
    /// </summary>
    private bool IsHoldingStill(EntityUid unitUid)
    {
        if (_containerSystem.IsEntityInContainer(unitUid) || _buckleSystem.IsBuckled(unitUid))
            return true;

        var holdEvent = new NpcGetDeliberateHoldEvent();
        RaiseLocalEvent(unitUid, ref holdEvent);
        return holdEvent.Holding;
    }

    /// <summary>
    ///     Where a unit is going: where it is steering to, or else where it was last ordered.
    /// </summary>
    private bool TryGetGoal(Entity<KsFieldCommanderUnitComponent> unit, out MapCoordinates goal)
    {
        if (_steeringQuery.TryComp(unit, out var steeringComponent) && steeringComponent.Coordinates.IsValid(EntityManager))
        {
            goal = _transformSystem.ToMapCoordinates(steeringComponent.Coordinates);
            return true;
        }

        if (unit.Comp.OrderCoordinates is { } orderCoordinates && orderCoordinates.IsValid(EntityManager))
        {
            goal = _transformSystem.ToMapCoordinates(orderCoordinates);
            return true;
        }

        goal = default;
        return false;
    }

    /// <summary>
    ///     What a unit is doing, as far as getting stuck goes: for the log and <c>ks_fcstuck</c>.
    /// </summary>
    public string Describe(Entity<KsFieldCommanderUnitComponent> unit)
    {
        var unitComponent = unit.Comp;
        var position = _transformSystem.GetMapCoordinates(unit);

        var steering = "-";
        if (_steeringQuery.TryComp(unit, out var steeringComponent))
        {
            steering = Loc.GetString("ks-fieldcommander-stuck-steering",
                ("status", steeringComponent.Status.ToString()),
                ("failed", steeringComponent.FailedPathCount),
                ("path", steeringComponent.CurrentPath.Count),
                ("pathfinding", steeringComponent.Pathfind ? 1 : 0),
                ("target", steeringComponent.Coordinates.IsValid(EntityManager)
                    ? FormatPosition(_transformSystem.ToMapCoordinates(steeringComponent.Coordinates))
                    : "-"),
                ("range", steeringComponent.Range.ToString("0.0")));
        }

        var task = "-";
        if (_htnQuery.TryComp(unit, out var htnComponent))
        {
            task = !htnComponent.Enabled
                ? Loc.GetString("ks-fieldcommander-stuck-htn-disabled")
                : htnComponent.Plan is { } plan
                    ? Loc.GetString("ks-fieldcommander-stuck-htn-plan",
                        ("operator", plan.CurrentOperator.GetType().Name),
                        ("index", plan.Index),
                        ("count", plan.Tasks.Count),
                        ("branches", string.Join(".", plan.BranchTraversalRecord)))
                    : Loc.GetString("ks-fieldcommander-stuck-htn-none");
        }

        return Loc.GetString("ks-fieldcommander-stuck-unit",
            ("unit", ToPrettyString(unit)),
            ("position", FormatPosition(position)),
            ("goal", unitComponent.GoalCoordinates is { } goal ? FormatPosition(goal) : "-"),
            ("best", unitComponent.BestDistance == float.MaxValue ? "-" : unitComponent.BestDistance.ToString("0.0")),
            ("seconds", KsFieldCommanderRuleSystem.FormatSeconds(_gameTiming.CurTime - unitComponent.LastProgressTime)),
            ("stage", unitComponent.StuckStage.ToString()),
            ("reason", unitComponent.StuckReason.ToString()),
            ("steering", steering),
            ("task", task));
    }

    private static string FormatPosition(MapCoordinates coordinates)
    {
        return $"({coordinates.Position.X:0.0}, {coordinates.Position.Y:0.0})";
    }
}
