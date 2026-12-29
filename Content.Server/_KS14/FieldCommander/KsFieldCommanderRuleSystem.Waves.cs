using System.Numerics;
using Content.Shared._KS14.FieldCommander;
using Content.Shared._KS14.Scenario.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.FieldCommander;

public sealed partial class KsFieldCommanderRuleSystem
{
    /// <summary>
    ///     The least a purchase takes off the budget, so that buying assets that cost nothing still comes to an end.
    /// </summary>
    private const float MinPurchaseCost = 0.01f;

    #region Budget

    /// <summary>
    ///     A wave's threat budget against <paramref name="defenders"/> living defenders, before anything carried over.
    /// </summary>
    public static float GetWaveBudget(KsFieldCommanderPhase phase, int defenders, float adaptiveMultiplier)
    {
        if (defenders <= 0)
            return 0f;

        return phase.Budget * (1f + phase.BudgetPerExtraDefender * (defenders - 1)) * adaptiveMultiplier;
    }

    /// <summary>
    ///     How many of the commander's units may be alive at once against <paramref name="defenders"/> living defenders.
    /// </summary>
    public static int GetMaxAlive(KsFieldCommanderRuleComponent component, int defenders)
    {
        var maxAlive = component.MaxAlive + (int)MathF.Floor(component.MaxAlivePerDefender * defenders) + GetEndlessExtraAlive(component);
        return Math.Min(maxAlive, component.HardMaxAlive);
    }

    /// <summary>
    ///     Eases off after the defenders took a beating, and presses harder after a wave that cost them nothing.
    /// </summary>
    public static float GetNextAdaptiveMultiplier(KsFieldCommanderRuleComponent component, float multiplier, int defenders, int defendersLost)
    {
        if (defendersLost == 0)
            multiplier *= component.AdaptiveStepUp;
        else if (defenders <= 0 || (float)defendersLost / (float)(defenders + defendersLost) >= component.HeavyLossFraction)
            multiplier *= component.AdaptiveStepDown;

        return Math.Clamp(multiplier, component.MinAdaptiveMultiplier, component.MaxAdaptiveMultiplier);
    }

    /// <summary>
    ///     Buys assets with <paramref name="budget"/>, at random by weight, until nothing more is affordable or another
    ///         purchase would put more than <paramref name="capacity"/> units in the field. Returns the indices bought
    ///         into <paramref name="purchases"/> and what was left of the budget.
    /// </summary>
    /// <param name="doctrine">Reweights the assets by their tags, if given.</param>
    public float BuyAssets(KsFieldCommanderRuleComponent component,
        float budget,
        int capacity,
        Dictionary<int, int> aliveByAsset,
        List<int> purchases,
        KsFieldCommanderDoctrine? doctrine = null)
    {
        var candidates = new List<int>();

        while (true)
        {
            candidates.Clear();
            var totalWeight = 0f;

            for (var i = 0; i < component.Assets.Count; i++)
            {
                var asset = component.Assets[i];

                var weight = GetAssetWeight(asset, doctrine);
                if (asset.Disabled ||
                    asset.MinPhase > component.PhaseIndex ||
                    asset.Cost > budget ||
                    !(weight > 0f) ||
                    !CanFieldAsset(asset, i, capacity, aliveByAsset))
                    continue;

                candidates.Add(i);
                totalWeight += weight;
            }

            if (candidates.Count == 0)
                return budget;

            var roll = _robustRandom.NextFloat() * totalWeight;
            var picked = candidates[^1];
            foreach (var candidate in candidates)
            {
                roll -= GetAssetWeight(component.Assets[candidate], doctrine);
                if (roll > 0f)
                    continue;

                picked = candidate;
                break;
            }

            var pickedAsset = component.Assets[picked];
            budget -= MathF.Max(pickedAsset.Cost, MinPurchaseCost);
            capacity -= pickedAsset.Count;
            aliveByAsset[picked] = aliveByAsset.GetValueOrDefault(picked) + pickedAsset.Count;
            purchases.Add(picked);
        }
    }

    #endregion

    #region Battlefield

    /// <summary>
    ///     What the commander knows of the field at one moment. It watches from orbit, so it always knows where the
    ///         defenders are.
    /// </summary>
    /// <param name="Defenders">Where every living defender is.</param>
    /// <param name="DeadDefenders">How many defenders are dead.</param>
    /// <param name="Objectives">Where every defender objective still standing is.</param>
    private readonly record struct Battlefield(List<MapCoordinates> Defenders, int DeadDefenders, List<MapCoordinates> Objectives)
    {
        /// <summary>
        ///     What everything is placed around: the defenders' objectives, or the defenders themselves once none is
        ///         left.
        /// </summary>
        public List<MapCoordinates> Anchors => Objectives.Count > 0 ? Objectives : Defenders;
    }

    private Battlefield SurveyBattlefield(KsFieldCommanderRuleComponent component)
    {
        var defenders = new List<MapCoordinates>();
        var deadDefenders = 0;

        var query = EntityQueryEnumerator<ScenarioFactionMemberComponent, MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var memberUid, out var memberComponent, out var mobStateComponent, out var transformComponent))
        {
            if (memberComponent.Id != component.DefenderFaction)
                continue;

            if (mobStateComponent.CurrentState == MobState.Dead)
            {
                deadDefenders++;
                continue;
            }

            defenders.Add(_transformSystem.GetMapCoordinates(memberUid, transformComponent));
        }

        var objectives = new List<MapCoordinates>();
        CollectDefenderObjectives(component, objectives);

        return new Battlefield(defenders, deadDefenders, objectives);
    }

    /// <summary>
    ///     Where every defender objective still standing is, but <paramref name="exceptUid"/>.
    /// </summary>
    private void CollectDefenderObjectives(KsFieldCommanderRuleComponent component, List<MapCoordinates> objectives, EntityUid? exceptUid = null)
    {
        var query = EntityQueryEnumerator<ScenarioObjectiveComponent, TransformComponent>();
        while (query.MoveNext(out var objectiveUid, out var objectiveComponent, out var transformComponent))
        {
            // One being removed, as a lost objective is, no longer stands.
            if (objectiveUid == exceptUid ||
                objectiveComponent.FactionId != component.DefenderFaction ||
                objectiveComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            objectives.Add(_transformSystem.GetMapCoordinates(objectiveUid, transformComponent));
        }
    }

    /// <summary>
    ///     The commander's living units, in total and by what they were bought as.
    /// </summary>
    private int CountLivingUnits(EntityUid ruleUid, Dictionary<int, int>? aliveByAsset)
    {
        var count = 0;
        // Not only mobs: a unit with no mob state, like a borg that is destroyed rather than killed, counts too.
        var query = EntityQueryEnumerator<KsFieldCommanderUnitComponent>();
        while (query.MoveNext(out var unitUid, out var unitComponent))
        {
            if (unitComponent.RuleUid != ruleUid ||
                !IsUnitAlive((unitUid, unitComponent)))
                continue;

            count++;

            if (aliveByAsset != null && !unitComponent.Mobik && unitComponent.AftermathStep < 0)
                aliveByAsset[unitComponent.AssetIndex] = aliveByAsset.GetValueOrDefault(unitComponent.AssetIndex) + 1;
        }

        return count;
    }

    #endregion

    #region Waves

    /// <summary>
    ///     Schedules the next wave, and tells the HUD and the ghosts waiting for its respawn window.
    /// </summary>
    private void SetNextWave(KsFieldCommanderRuleComponent component, TimeSpan time)
    {
        component.NextWaveTime = time;
        UpdateWaveStatus(component);
        RefreshRespawnWindow();
    }

    /// <summary>
    ///     Finds the map the wave status lives on, once the rule has a battlefield, and puts it there.
    /// </summary>
    private void PrepareWaveStatus(KsFieldCommanderRuleComponent component)
    {
        var objectives = new List<MapCoordinates>();
        CollectDefenderObjectives(component, objectives);
        if (objectives.Count == 0 || _mapSystem.GetMapOrInvalid(objectives[0].MapId) is not { Valid: true } mapUid)
            return;

        component.WaveStatusMapUid = mapUid;
        UpdateWaveStatus(component);
    }

    private void UpdateWaveStatus(KsFieldCommanderRuleComponent component)
    {
        if (component.WaveStatusMapUid is not { } mapUid || TerminatingOrDeleted(mapUid))
            return;

        var statusComponent = EnsureComp<KsFieldCommanderWaveStatusComponent>(mapUid);
        statusComponent.Wave = component.WavesSent;
        statusComponent.NextWaveTime = component.NextWaveTime == TimeSpan.MaxValue ? null : component.NextWaveTime;
        statusComponent.Paused = component.PausedAt != null;
        Dirty(mapUid, statusComponent);
    }

    private void ClearWaveStatus(KsFieldCommanderRuleComponent component)
    {
        if (component.WaveStatusMapUid is not { } mapUid)
            return;

        component.WaveStatusMapUid = null;
        if (!TerminatingOrDeleted(mapUid))
            RemComp<KsFieldCommanderWaveStatusComponent>(mapUid);
    }

    private void SendWave(Entity<KsFieldCommanderRuleComponent> rule, KsFieldCommanderPhase phase)
    {
        var component = rule.Comp;
        var battlefield = SurveyBattlefield(component);
        if (battlefield.Defenders.Count == 0)
            return;

        AdaptToLosses(component, battlefield);

        var waveBudget = GetWaveBudget(phase, battlefield.Defenders.Count, component.AdaptiveMultiplier);
        var budgetScale = GetEndlessBudgetScale(component);
        var budget = component.CarriedBudget + waveBudget * budgetScale;
        if (!TryPlanWave(rule, battlefield, budget, out var plan))
            return;

        var delivery = Deliver(rule, plan.Purchases, battlefield);

        // A queued wave that could not go waits for the next.
        if (delivery.Sent == 0 && plan.QueuedWave != null)
            component.QueuedWaves.Insert(0, plan.QueuedWave);

        // Saving up lets a later wave afford something big, but never more than one wave's worth. What found nowhere
        //      to go keeps what it would have spent, whether the whole wave or a part of it. A queued wave spent nothing.
        var unspent = plan.Leftover;
        if (plan.QueuedWave == null)
            unspent = delivery.Sent > 0 ? unspent + delivery.StrandedCost : budget;

        component.CarriedBudget = Math.Clamp(unspent, 0f, MathF.Max(0f, phase.Budget * budgetScale));

        var struck = _robustRandom.Prob(Math.Clamp(phase.StrikeChance, 0f, 1f)) && TryStrike(component, battlefield);

        if (delivery.Sent == 0 && !struck)
            return;

        component.WavesSent++;

        // A queued wave buys no guaranteed assets, so it leaves the phase's first ones to come with the next.
        if (plan.QueuedWave == null)
            component.PhaseWavesSent++;

        if (component.Endless)
            component.EndlessWavesSent++;

        UpdateWaveStatus(component);

        if (delivery.Sent > 0)
            AnnounceWave(component, battlefield, plan, delivery);
    }

    /// <summary>
    ///     Sets how hard this wave hits from how the defenders fared against the last.
    /// </summary>
    private void AdaptToLosses(KsFieldCommanderRuleComponent component, Battlefield battlefield)
    {
        var defendersLost = Math.Max(0, battlefield.DeadDefenders - component.DeadDefendersAtLastWave);
        if (component.WavesSent > 0)
            component.AdaptiveMultiplier = GetNextAdaptiveMultiplier(component, component.AdaptiveMultiplier, battlefield.Defenders.Count, defendersLost);

        component.DeadDefendersAtLastWave = battlefield.DeadDefenders;
    }

    /// <summary>
    ///     What a wave is to be made of.
    /// </summary>
    /// <param name="Purchases">Indices into <see cref="KsFieldCommanderRuleComponent.Assets"/>, one per purchase.</param>
    /// <param name="Leftover">What the purchases leave of the budget.</param>
    /// <param name="QueuedWave">The wave written out in advance that this is, if it is one.</param>
    private readonly record struct WavePlan(List<int> Purchases, float Leftover, KsFieldCommanderDoctrine? Doctrine, KsFieldCommanderQueuedWave? QueuedWave);

    /// <summary>
    ///     Decides what the next wave is made of: a queued one if there is one, or else what <paramref name="budget"/>
    ///         buys. False if the commander sends nothing more of its own.
    /// </summary>
    private bool TryPlanWave(Entity<KsFieldCommanderRuleComponent> rule, Battlefield battlefield, float budget, out WavePlan plan)
    {
        var component = rule.Comp;
        var purchases = new List<int>();
        var aliveByAsset = new Dictionary<int, int>();
        var alive = CountLivingUnits(rule.Owner, aliveByAsset);
        plan = default;

        // A wave written out in advance comes in place of what the budget would buy, and costs nothing: the budget
        //      carried in stays as it was.
        if (TryTakeQueuedWave(rule, component.HardMaxAlive - alive, purchases, out var queuedWave))
        {
            component.DoctrineIndex = -1;
            plan = new WavePlan(purchases, component.CarriedBudget, Doctrine: null, queuedWave);
            return true;
        }

        // The ending: the commander has nothing left to buy with, only an admin's queued wave still goes (see .Mobik).
        if (IsMobikEnding(component))
            return false;

        component.DoctrineIndex = PickDoctrine(component);
        var doctrine = component.DoctrineIndex >= 0 ? component.Doctrines[component.DoctrineIndex] : null;

        // What has to come first, charged to the budget; then whatever the doctrine spends of the rest. What it
        //      holds back is left over, to carry.
        var capacity = GetMaxAlive(component, battlefield.Defenders.Count) - alive;
        var guaranteedCost = BuyGuaranteedAssets(component, component.WavesSent + 1, ref capacity, aliveByAsset, purchases);
        var available = budget - guaranteedCost;
        var spendable = GetSpendableBudget(available, doctrine);
        var leftover = available - (spendable - BuyAssets(component, spendable, capacity, aliveByAsset, purchases, doctrine));
        plan = new WavePlan(purchases, leftover, doctrine, QueuedWave: null);
        return true;
    }

    /// <summary>
    ///     Tells both sides of a wave that went, and of what came with it.
    /// </summary>
    private void AnnounceWave(KsFieldCommanderRuleComponent component, Battlefield battlefield, WavePlan plan, WaveDelivery delivery)
    {
        // Where the wave as a whole is coming from, as the defenders' sensors would see it.
        var direction = delivery.ArrivalCount > 0
            ? GetCompassDirection(delivery.ArrivalSum / delivery.ArrivalCount - GetBaseCentre(component, battlefield.Anchors))
            : string.Empty;

        LocId? taunt = null;
        if (plan.QueuedWave is { } queuedWave && !string.IsNullOrWhiteSpace(queuedWave.Announcement))
            AnnounceQueuedWave(component, queuedWave.Announcement);
        else
            taunt = PickRandom(component.WaveAnnouncements);

        Transmit(component, taunt, major: false, component.WaveIntel,
            ("count", delivery.Sent), ("direction", direction), ("number", component.WavesSent));

        if (plan.Doctrine is { } doctrine)
            Transmit(component, doctrine.Announcement, major: false, doctrine.Intel);

        // Once each for whatever came, however many of it.
        var reported = new HashSet<KsFieldCommanderAsset>();
        foreach (var assetIndex in delivery.Arrived)
        {
            var asset = component.Assets[assetIndex];
            if (reported.Add(asset))
                Transmit(component, asset.Announcement, major: false, asset.Intel);
        }
    }

    /// <summary>
    ///     Spawns one unit of the asset at <paramref name="assetIndex"/> on the commander's side, and counts it sent.
    /// </summary>
    /// <param name="holdPosition">
    ///     Never gives it orders, whatever its asset says: it fights whoever comes, and nothing sends it away.
    /// </param>
    /// <param name="countSent">Whether it counts as sent: not for one sent again in place of a stuck one.</param>
    private EntityUid? SpawnUnit(Entity<KsFieldCommanderRuleComponent> rule,
        int assetIndex,
        EntityCoordinates coordinates,
        bool holdPosition = false,
        bool countSent = true)
    {
        return SpawnAssetUnit(rule, rule.Comp.Assets[assetIndex], assetIndex, coordinates, mobik: false, holdPosition, countSent);
    }

    /// <summary>
    ///     Spawns one unit of <paramref name="asset"/> on the commander's side: one of its assets, at
    ///         <paramref name="assetIndex"/>, or else the <paramref name="mobik"/>.
    /// </summary>
    private EntityUid? SpawnAssetUnit(Entity<KsFieldCommanderRuleComponent> rule,
        KsFieldCommanderAsset asset,
        int assetIndex,
        EntityCoordinates coordinates,
        bool mobik,
        bool holdPosition,
        bool countSent)
    {
        EntityUid unitUid;

        if (asset.Humanoid is { } humanoid)
            unitUid = _randomHumanoidSystem.SpawnRandomHumanoid(humanoid, coordinates, Loc.GetString(asset.HumanoidName));
        else if (asset.Entity is { } entity)
            unitUid = SpawnAtPosition(entity, coordinates);
        else
            return null;

        // Joins the side so that what it captures is the commander's, and counted for the round.
        var factionMemberComponent = EnsureComp<ScenarioFactionMemberComponent>(unitUid);
        factionMemberComponent.Id = rule.Comp.Faction;
        Dirty(unitUid, factionMemberComponent);

        var unitComponent = EnsureComp<KsFieldCommanderUnitComponent>(unitUid);
        unitComponent.RuleUid = rule.Owner;
        unitComponent.AssetIndex = assetIndex;
        unitComponent.Mobik = mobik;
        unitComponent.GiveOrders = asset.GiveOrders && !holdPosition;
        unitComponent.HoldPosition = holdPosition;
        _unitProgressSystem.Reset(unitComponent);
        BlockRcdForSentUnit(rule.Comp);

        if (countSent)
            rule.Comp.UnitsSent++;

        return unitUid;
    }

    /// <summary>
    ///     What a unit was sent as: one of the assets, or the mobik. False if its asset is gone, the list having been
    ///         changed since.
    /// </summary>
    private static bool TryGetUnitAsset(KsFieldCommanderRuleComponent component,
        KsFieldCommanderUnitComponent unitComponent,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out KsFieldCommanderAsset? asset)
    {
        if (unitComponent.Mobik)
            asset = component.Mobik?.Unit;
        else if (unitComponent.AftermathStep >= 0)
            asset = TryGetAftermathAsset(component, unitComponent.AftermathStep, unitComponent.AftermathGroup, unitComponent.AssetIndex);
        else if (unitComponent.AssetIndex >= 0 && unitComponent.AssetIndex < component.Assets.Count)
            asset = component.Assets[unitComponent.AssetIndex];
        else
            asset = null;

        return asset != null;
    }

    #endregion

    #region Reinforcements

    /// <summary>
    ///     Drops a pod of supplies beside one of the defenders' safe zones, well inside it.
    /// </summary>
    private void DropReinforcements(KsFieldCommanderRuleComponent component, EntProtoId podPrototype)
    {
        if (component.SafeZones.Count == 0)
            return;

        var zone = _robustRandom.Pick(component.SafeZones);
        if (TryFindFreeTileAround(zone.Center, 1f, MathF.Max(1.5f, zone.Radius * 0.6f), component.PlacementAttempts, out var tileCoordinates))
            SpawnAtPosition(podPrototype, tileCoordinates);
    }

    #endregion
}
