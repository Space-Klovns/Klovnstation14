using System.Linq;
using Content.Server._KS14.Dissolve;
using Content.Server._KS14.NPC.Utility;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Robust.Shared.Map;

namespace Content.Server._KS14.FieldCommander;

public sealed partial class KsFieldCommanderRuleSystem
{
    #region Stuck units

    // What is done about a unit that gets nowhere. Whether it does is KsFieldCommanderUnitProgressSystem's.

    [Dependency] private KsDissolveSystem _dissolveSystem = default!;
    [Dependency] private NPCSteeringSystem _npcSteeringSystem = default!;
    [Dependency] private HTNSystem _htnSystem = default!;
    [Dependency] private KsFieldCommanderUnitProgressSystem _unitProgressSystem = default!;
    [Dependency] private EntityQuery<NPCSteeringComponent> _steeringQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;

    private readonly List<Entity<KsFieldCommanderUnitComponent>> _stuckCheckUnits = new();

    /// <summary>
    ///     Which recovery step a unit that has got nowhere for <paramref name="stuckFor"/> is due.
    /// </summary>
    public static KsFieldCommanderStuckStage GetStuckStage(KsFieldCommanderRuleComponent component, TimeSpan stuckFor)
    {
        if (stuckFor >= component.StuckRelocateAfter)
            return KsFieldCommanderStuckStage.Relocate;

        if (stuckFor >= component.StuckNudgeAfter)
            return KsFieldCommanderStuckStage.Nudge;

        return stuckFor >= component.StuckReorderAfter
            ? KsFieldCommanderStuckStage.Reorder
            : KsFieldCommanderStuckStage.None;
    }

    /// <summary>
    ///     Looks at how far each of the rule's units has got since the last orders, and takes the next recovery step
    ///         with any that is getting nowhere. Each step is logged with what the unit was doing, for finding out why.
    /// </summary>
    private void CheckStuckUnits(Entity<KsFieldCommanderRuleComponent> rule, Battlefield battlefield)
    {
        _stuckCheckUnits.Clear();

        var query = EntityQueryEnumerator<KsFieldCommanderUnitComponent>();
        while (query.MoveNext(out var unitUid, out var unitComponent))
        {
            if (unitComponent.RuleUid == rule.Owner && IsUnitAlive((unitUid, unitComponent)))
                _stuckCheckUnits.Add((unitUid, unitComponent));
        }

        // Gathered first: a step may take a unit off the field, and send another.
        foreach (var unit in _stuckCheckUnits)
        {
            if (!TerminatingOrDeleted(unit) && unit.Comp.LifeStage <= ComponentLifeStage.Running)
                CheckStuck(rule, unit, battlefield);
        }

        _stuckCheckUnits.Clear();
    }

    private void CheckStuck(Entity<KsFieldCommanderRuleComponent> rule, Entity<KsFieldCommanderUnitComponent> unit, Battlefield battlefield)
    {
        var component = rule.Comp;
        var unitComponent = unit.Comp;
        var position = _transformSystem.GetMapCoordinates(unit);

        if (_unitProgressSystem.UpdateProgress(component, unit, position, battlefield.Defenders, out var goal))
            return;

        // Steering that has given up on a path won't find one by waiting: on to the next step now.
        var noPath = _unitProgressSystem.TakePathFailure(unit);
        var stage = GetDueStage(component, unitComponent, noPath);

        // Each step is taken once; a held-back nudge and the last step are tried again, for as long as a defender is
        // watching.
        if (stage == KsFieldCommanderStuckStage.None ||
            stage <= unitComponent.StuckStage && stage != KsFieldCommanderStuckStage.Relocate && unitComponent.NudgeHeldSince == null)
            return;

        // Said once per step: a step tried again while a defender watches says so only when that changes.
        if (stage != unitComponent.StuckStage)
            Log.Info($"Field commander unit stuck, {stage}: {_unitProgressSystem.Describe(unit)}");

        unitComponent.StuckStage = stage;
        unitComponent.StuckReason = noPath ? KsFieldCommanderStuckReason.NoPath : KsFieldCommanderStuckReason.NoProgress;

        switch (stage)
        {
            case KsFieldCommanderStuckStage.Reorder:
                ReorderStuckUnit(component, unit, battlefield, position, goal);
                break;
            case KsFieldCommanderStuckStage.Nudge:
                NudgeStuckUnit(component, unit, battlefield, position, goal);
                break;
            case KsFieldCommanderStuckStage.Relocate:
                // Watched too long to be taken off the field: a nudge still owed can at least get it unstuck.
                if (!RelocateStuckUnit(rule, unit, battlefield, position) && unitComponent.NudgeHeldSince != null)
                    NudgeStuckUnit(component, unit, battlefield, position, goal);
                break;
        }
    }

    /// <summary>
    ///     The recovery step a unit that is getting nowhere is due: by how long it has been, or the next one at once when its
    ///         steering found no path.
    /// </summary>
    private KsFieldCommanderStuckStage GetDueStage(KsFieldCommanderRuleComponent component, KsFieldCommanderUnitComponent unitComponent, bool noPath)
    {
        var stage = GetStuckStage(component, _gameTiming.CurTime - unitComponent.LastProgressTime);

        if (noPath)
        {
            var next = (KsFieldCommanderStuckStage)Math.Min((int)unitComponent.StuckStage + 1, (int)KsFieldCommanderStuckStage.Relocate);
            if (next > stage)
                stage = next;
        }

        // Put somewhere to stay, it is never sent from somewhere else: a nudge is as far as it goes.
        if (unitComponent.HoldPosition && stage > KsFieldCommanderStuckStage.Nudge)
            stage = KsFieldCommanderStuckStage.Nudge;

        // A nudge held back by a defender watching is still owed, whatever the clock says: stay at the step reached.
        if (unitComponent.NudgeHeldSince != null && stage < unitComponent.StuckStage)
            stage = unitComponent.StuckStage;

        return stage;
    }

    /// <summary>
    ///     Points a unit that takes orders at the nearest anchor other than the one it is stuck going to, drops its
    ///         path, and has it plan again.
    /// </summary>
    private void ReorderStuckUnit(KsFieldCommanderRuleComponent component,
        Entity<KsFieldCommanderUnitComponent> unit,
        Battlefield battlefield,
        MapCoordinates position,
        MapCoordinates goal)
    {
        if (unit.Comp.GiveOrders)
        {
            MapCoordinates? next = null;
            var nextDistance = float.MaxValue;

            foreach (var anchor in battlefield.Anchors)
            {
                if (anchor.MapId != position.MapId ||
                    NpcCoordinates.IsWithin(anchor, goal, component.StuckArrivedDistance) ||
                    IsInSafeZone(component, anchor))
                    continue;

                var anchorDistance = (anchor.Position - position.Position).LengthSquared();
                if (anchorDistance >= nextDistance)
                    continue;

                next = anchor;
                nextDistance = anchorDistance;
            }

            OrderUnitTo(unit, next ?? goal);
        }

        if (_steeringQuery.TryComp(unit, out var steeringComponent))
        {
            steeringComponent.PathfindToken?.Cancel();
            steeringComponent.PathfindToken = null;
            steeringComponent.CurrentPath.Clear();
            steeringComponent.FailedPathCount = 0;
        }

        _npcSensorSystem.RequestReplan(unit);
    }

    /// <summary>
    ///     Throws a unit's steering away, which fails the move it was on and so has it plan again, and moves it onto
    ///         the free tile beside it nearest where it was going, where no defender can see it go. Seen, the move
    ///         waits for a later check; held back longer than <see cref="KsFieldCommanderRuleComponent.StuckNudgeInSightAfter"/>,
    ///         it is made in sight anyway.
    /// </summary>
    private void NudgeStuckUnit(KsFieldCommanderRuleComponent component,
        Entity<KsFieldCommanderUnitComponent> unit,
        Battlefield battlefield,
        MapCoordinates position,
        MapCoordinates goal)
    {
        var curTime = _gameTiming.CurTime;
        var firstTry = unit.Comp.NudgeHeldSince == null;

        // Nobody sees steering go: that much happens at once.
        if (firstTry)
            _unitProgressSystem.DropSteering(unit);

        var forced = unit.Comp.NudgeHeldSince is { } heldSince &&
                     curTime - heldSince >= component.StuckNudgeInSightAfter;
        var seenHere = !forced && IsSeenByDefenders(component, position, battlefield.Defenders);

        var anyFree = false;
        var best = seenHere ? null : FindNudgeTile(component, battlefield, position, goal, forced, out anyFree);

        if (best is { } bestCoordinates)
        {
            _transformSystem.SetCoordinates(unit, bestCoordinates);
            if (forced)
                Log.Info($"Field commander unit {ToPrettyString(unit)} was held back from a nudge for too long, and was moved in a defender's sight.");
        }
        else if (seenHere || anyFree)
        {
            // Somewhere to go, but a defender would see it: try again at the next check.
            if (firstTry)
            {
                unit.Comp.NudgeHeldSince = curTime;
                _npcSensorSystem.RequestReplan(unit);
            }

            if (!unit.Comp.HeldBackLogged)
                Log.Info($"Field commander unit {ToPrettyString(unit)} is stuck but a defender would see it nudged, and stays for now.");

            unit.Comp.HeldBackLogged = true;
            return;
        }

        unit.Comp.NudgeHeldSince = null;
        unit.Comp.HeldBackLogged = false;
        _npcSensorSystem.RequestReplan(unit);
    }

    /// <summary>
    ///     The free tile beside <paramref name="position"/> nearest <paramref name="goal"/>, out of every defender's
    ///         sight unless <paramref name="allowSeen"/>. Null if there is none.
    /// </summary>
    /// <param name="anyFree">Whether any tile beside it is free, seen or not.</param>
    private EntityCoordinates? FindNudgeTile(KsFieldCommanderRuleComponent component,
        Battlefield battlefield,
        MapCoordinates position,
        MapCoordinates goal,
        bool allowSeen,
        out bool anyFree)
    {
        EntityCoordinates? best = null;
        var bestDistance = float.MaxValue;
        anyFree = false;

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (x == 0 && y == 0)
                    continue;

                var candidate = new MapCoordinates(position.Position + new System.Numerics.Vector2(x, y), position.MapId);
                if (!TryGetFreeTile(candidate, out var tileCoordinates, out var tileMapCoordinates))
                    continue;

                // Corner to corner only where it could squeeze past: with both tiles beside it blocked (a diagonal
                //      line of sandbags), that tile is on the far side of what it is stuck behind.
                if (x != 0 && y != 0 &&
                    !TryGetFreeTile(new MapCoordinates(position.Position + new System.Numerics.Vector2(x, 0), position.MapId), out _, out _) &&
                    !TryGetFreeTile(new MapCoordinates(position.Position + new System.Numerics.Vector2(0, y), position.MapId), out _, out _))
                    continue;

                anyFree = true;

                var candidateDistance = (tileMapCoordinates.Position - goal.Position).LengthSquared();
                if (candidateDistance >= bestDistance ||
                    !allowSeen && IsSeenByDefenders(component, tileMapCoordinates, battlefield.Defenders))
                    continue;

                best = tileCoordinates;
                bestDistance = candidateDistance;
            }
        }

        return best;
    }

    /// <summary>
    ///     Out of every defender's sight, dissolves a unit away and sends one like it from where a wave on foot would
    ///         come from, or puts its cost back in the budget if there is nowhere. Seen, it waits for the next check.
    /// </summary>
    /// <returns>Whether it was taken off the field; false while a defender sees it.</returns>
    private bool RelocateStuckUnit(Entity<KsFieldCommanderRuleComponent> rule,
        Entity<KsFieldCommanderUnitComponent> unit,
        Battlefield battlefield,
        MapCoordinates position)
    {
        var component = rule.Comp;
        if (IsSeenByDefenders(component, position, battlefield.Defenders))
        {
            if (!unit.Comp.HeldBackLogged)
                Log.Info($"Field commander unit {ToPrettyString(unit)} is stuck but in sight of a defender, and stays for now.");

            unit.Comp.HeldBackLogged = true;
            return false;
        }

        // Sent by the ending rather than bought: nothing to refund, so it goes only where it can be sent again.
        if (unit.Comp.Mobik || unit.Comp.AftermathStep >= 0)
            return RelocateEndingUnit(rule, unit, battlefield);

        var assetIndex = unit.Comp.AssetIndex;
        TakeOffField(unit);

        if (assetIndex < 0 || assetIndex >= component.Assets.Count)
            return true;

        if (TryFindPlacement(component, battlefield,
                component.MinSpawnDistance, component.MaxSpawnDistance,
                minObjectiveDistance: component.MinSpawnDistance,
                minDefenderDistance: component.MinDefenderDistance,
                hidden: true,
                out var coordinates,
                outsideFog: true) &&
            SpawnUnit(rule, assetIndex, coordinates, countSent: false) is { } replacementUid)
        {
            component.StuckUnitsRelocated++;
            var replacement = new Entity<KsFieldCommanderUnitComponent>(replacementUid, Comp<KsFieldCommanderUnitComponent>(replacementUid));
            if (replacement.Comp.GiveOrders)
                OrderUnit(component, replacement, battlefield);

            Log.Info($"Field commander unit {ToPrettyString(unit)} was sent again as {ToPrettyString(replacementUid)} at {_transformSystem.ToMapCoordinates(coordinates)}.");
            return true;
        }

        // One purchase brings Count of them for its Cost: this one's share is what comes back.
        var asset = component.Assets[assetIndex];
        component.CarriedBudget += asset.Cost / Math.Max(asset.Count, 1);
        component.StuckUnitsRefunded++;
        Log.Info($"Field commander unit {ToPrettyString(unit)} had nowhere to be sent again; its cost went back in the budget.");
        return true;
    }

    /// <summary>
    ///     Dissolves a unit away. No longer the commander's: it stops counting at once, and a kill during the dissolve
    ///         pays nothing.
    /// </summary>
    private void TakeOffField(Entity<KsFieldCommanderUnitComponent> unit)
    {
        RemComp<KsFieldCommanderUnitComponent>(unit);
        _npcSteeringSystem.Unregister(unit);
        if (_htnQuery.TryComp(unit, out var htnComponent))
            _htnSystem.SetHTNEnabled((unit, htnComponent), false);
        _dissolveSystem.Dissolve(unit);
    }

    /// <summary>
    ///     How many of a rule's units are stuck now, at any step.
    /// </summary>
    public int CountStuckUnits(EntityUid ruleUid)
    {
        var count = 0;
        var query = EntityQueryEnumerator<KsFieldCommanderUnitComponent>();
        while (query.MoveNext(out var unitUid, out var unitComponent))
        {
            if (unitComponent.RuleUid == ruleUid &&
                unitComponent.StuckStage != KsFieldCommanderStuckStage.None &&
                IsUnitAlive((unitUid, unitComponent)))
                count++;
        }

        return count;
    }

    /// <summary>
    ///     Every unit of a rule that has got nowhere for at least <paramref name="minimum"/>, longest first, described.
    /// </summary>
    public List<string> DescribeStuckUnits(EntityUid ruleUid, TimeSpan minimum)
    {
        var curTime = _gameTiming.CurTime;
        var units = new List<Entity<KsFieldCommanderUnitComponent>>();

        var query = EntityQueryEnumerator<KsFieldCommanderUnitComponent>();
        while (query.MoveNext(out var unitUid, out var unitComponent))
        {
            // The dead are not checked, and lie where they fell.
            if (unitComponent.RuleUid == ruleUid &&
                curTime - unitComponent.LastProgressTime >= minimum &&
                IsUnitAlive((unitUid, unitComponent)))
                units.Add((unitUid, unitComponent));
        }

        return units
            .OrderBy(unit => unit.Comp.LastProgressTime)
            .Select(_unitProgressSystem.Describe)
            .ToList();
    }

    #endregion
}
