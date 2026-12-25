using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server._KS14.FieldCommander;

public sealed partial class KsFieldCommanderRuleSystem
{
    #region Delivery

    /// <summary>
    ///     What became of a wave's purchases.
    /// </summary>
    private sealed class WaveDelivery
    {
        /// <summary>
        ///     How many units went.
        /// </summary>
        public int Sent;

        /// <summary>
        ///     Where each group arrived, added up, and how many groups that was.
        /// </summary>
        public Vector2 ArrivalSum;
        public int ArrivalCount;

        /// <summary>
        ///     The purchases that arrived, as indices into <see cref="KsFieldCommanderRuleComponent.Assets"/>.
        /// </summary>
        public readonly List<int> Arrived = new();

        /// <summary>
        ///     What the purchases that found nowhere to arrive had cost.
        /// </summary>
        public float StrandedCost;
    }

    /// <summary>
    ///     Sends the purchased assets in, in groups: on foot from out of sight, or by pod.
    /// </summary>
    private WaveDelivery Deliver(Entity<KsFieldCommanderRuleComponent> rule, List<int> purchases, Battlefield battlefield)
    {
        var footGroup = new List<int>();
        var podGroup = new List<int>();
        var delivery = new WaveDelivery();

        foreach (var assetIndex in purchases)
        {
            var asset = rule.Comp.Assets[assetIndex];
            var byPod = asset.Delivery == KsFieldCommanderDelivery.Pod;
            var group = byPod ? podGroup : footGroup;
            var limit = byPod ? rule.Comp.MaxPerPod : rule.Comp.MaxPerGroup;

            if (group.Count > 0 && CountGroup(rule.Comp, group) + asset.Count > limit)
            {
                DeliverGroup(rule, group, asset.Delivery, battlefield, delivery);
                group.Clear();
            }

            group.Add(assetIndex);
        }

        DeliverGroup(rule, footGroup, KsFieldCommanderDelivery.Foot, battlefield, delivery);
        DeliverGroup(rule, podGroup, KsFieldCommanderDelivery.Pod, battlefield, delivery);
        return delivery;
    }

    private static int CountGroup(KsFieldCommanderRuleComponent component, List<int> group)
    {
        var count = 0;
        foreach (var assetIndex in group)
            count += component.Assets[assetIndex].Count;

        return count;
    }

    private void DeliverGroup(Entity<KsFieldCommanderRuleComponent> rule,
        List<int> group,
        KsFieldCommanderDelivery method,
        Battlefield battlefield,
        WaveDelivery delivery)
    {
        if (group.Count == 0)
            return;

        var component = rule.Comp;
        EntityCoordinates coordinates;
        EntityUid? podUid = null;

        if (method == KsFieldCommanderDelivery.Foot &&
            TryFindPlacement(component, battlefield,
                component.MinSpawnDistance, component.MaxSpawnDistance,
                minObjectiveDistance: component.MinSpawnDistance,
                minDefenderDistance: component.MinDefenderDistance,
                hidden: true,
                out var footCoordinates,
                outsideFog: true))
        {
            coordinates = footCoordinates;
        }
        // Nowhere out of sight to walk in from, or meant to come by air anyway.
        else if (TryLandPod(component, battlefield, out var podCoordinates, out var landedPodUid))
        {
            coordinates = podCoordinates;
            podUid = landedPodUid;
        }
        else
        {
            foreach (var assetIndex in group)
                delivery.StrandedCost += MathF.Max(component.Assets[assetIndex].Cost, 0f);

            return;
        }

        delivery.ArrivalSum += _transformSystem.ToMapCoordinates(coordinates).Position;
        delivery.ArrivalCount++;
        delivery.Arrived.AddRange(group);
        delivery.Sent += SpawnGroup(rule, group, coordinates, podUid);
    }

    /// <summary>
    ///     Finds where a pod may land and spawns it there, for its passengers to board. False, with nothing spawned, if
    ///         there is nowhere.
    /// </summary>
    private bool TryLandPod(KsFieldCommanderRuleComponent component, Battlefield battlefield, out EntityCoordinates coordinates, out EntityUid podUid)
    {
        podUid = default;
        if (!TryFindPlacement(component, battlefield,
                component.MinPodObjectiveDistance, component.MaxSpawnDistance,
                minObjectiveDistance: component.MinPodObjectiveDistance,
                minDefenderDistance: component.MinPodDefenderDistance,
                hidden: false,
                out coordinates))
            return false;

        podUid = SpawnAtPosition(component.PodPrototype, coordinates);
        return true;
    }

    /// <summary>
    ///     Puts a unit in a pod, or beside it if it will not go in.
    /// </summary>
    private void BoardPod(EntityUid unitUid, EntityUid podUid)
    {
        if (!_supplyPodPassengerSystem.TryBoard(unitUid, podUid))
            Log.Warning($"{ToPrettyString(unitUid)} could not board {ToPrettyString(podUid)}, and arrives beside it.");
    }

    private int SpawnGroup(Entity<KsFieldCommanderRuleComponent> rule, List<int> group, EntityCoordinates coordinates, EntityUid? podUid)
    {
        var spawned = 0;

        foreach (var assetIndex in group)
        {
            var asset = rule.Comp.Assets[assetIndex];
            for (var i = 0; i < asset.Count; i++)
            {
                if (SpawnUnit(rule, assetIndex, coordinates) is not { } unitUid)
                    continue;

                spawned++;

                if (podUid is { } pod)
                    BoardPod(unitUid, pod);
            }
        }

        return spawned;
    }

    #endregion
}
