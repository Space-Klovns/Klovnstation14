#nullable enable
using System;
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.Pow3r;
using Robust.Shared.Threading;
using static Content.Server.Power.Pow3r.PowerState;

namespace Content.IntegrationTests.Tests._KS14.Power;

using Network = Content.Server.Power.Pow3r.PowerState.Network;

/// <summary>
///     The solver leaves memberless networks out of its layers, refills the same layer lists on a regroup and solves a
///         layer in large batches. None of that may change a single bit of what it computes.
/// </summary>
[TestFixture]
public sealed class KsPowerSolverEquivalenceTest : GameTest
{
    // Enough populated networks in the lowest layer that it is split across threads.
    private const int LeafNetworks = 700;
    private const int EmptyNetworks = 900;
    private const int MiddleNetworks = 40;
    private const int TopNetworks = 5;
    private const int Ticks = 400;
    private const float FrameTime = 1f / 30f;

    [Test]
    public async Task MatchesSolvingEveryNetworkSerially()
    {
        var parallelManager = Server.ResolveDependency<IParallelManager>();

        await Server.WaitAssertion(() =>
        {
            var subject = new Grid(padEmptyNetworks: false);
            var reference = new Grid(padEmptyNetworks: true);
            var subjectSolver = new BatteryRampPegSolver();
            var referenceSolver = new BatteryRampPegSolver(disableParallel: true);
            var random = new System.Random(2);

            for (var tick = 0; tick < Ticks; tick++)
            {
                if (tick % 7 == 3)
                {
                    var plain = random.Next(subject.Plain.Count);
                    var battery = random.Next(subject.Links.Count);
                    foreach (var grid in new[] { subject, reference })
                    {
                        grid.TogglePlain(plain);
                        grid.ToggleLink(battery);
                        grid.State.GroupedNets = null;
                    }

                    reference.State.KsLayers = new();
                }

                subjectSolver.Tick(FrameTime, subject.State, parallelManager);
                referenceSolver.Tick(FrameTime, reference.State, parallelManager);
                AssertSame(subject, reference, tick);
            }
        });
    }

    private static void AssertSame(Grid subject, Grid reference, int tick)
    {
        for (var i = 0; i < subject.Networks.Count; i++)
        {
            var (a, b) = (subject.Networks[i], reference.Networks[i]);
            Same(a.LastCombinedLoad, b.LastCombinedLoad, "load of network", i, tick);
            Same(a.LastCombinedSupply, b.LastCombinedSupply, "supply of network", i, tick);
            Same(a.LastCombinedMaxSupply, b.LastCombinedMaxSupply, "max supply of network", i, tick);
        }

        for (var i = 0; i < subject.Loads.Count; i++)
        {
            Same(subject.Loads[i].ReceivingPower, reference.Loads[i].ReceivingPower, "load", i, tick);
        }

        for (var i = 0; i < subject.Supplies.Count; i++)
        {
            var (a, b) = (subject.Supplies[i], reference.Supplies[i]);
            Same(a.CurrentSupply, b.CurrentSupply, "supply", i, tick);
            Same(a.SupplyRampPosition, b.SupplyRampPosition, "ramp of supply", i, tick);
        }

        for (var i = 0; i < subject.Batteries.Count; i++)
        {
            var (a, b) = (subject.Batteries[i], reference.Batteries[i]);
            Same(a.CurrentStorage, b.CurrentStorage, "storage of battery", i, tick);
            Same(a.CurrentSupply, b.CurrentSupply, "supply of battery", i, tick);
            Same(a.CurrentReceiving, b.CurrentReceiving, "charge of battery", i, tick);
            Same(a.SupplyRampPosition, b.SupplyRampPosition, "ramp of battery", i, tick);
            Same(a.LoadingNetworkDemand, b.LoadingNetworkDemand, "demand on battery", i, tick);
        }
    }

    private static void Same(float subject, float reference, string what, int index, int tick)
    {
        if (BitConverter.SingleToInt32Bits(subject) != BitConverter.SingleToInt32Bits(reference))
            Assert.Fail($"{what} {index} on tick {tick}: {subject} instead of {reference}");
    }

    /// <summary>
    ///     Three layers of networks joined by batteries, with many memberless ones, built the same way every time.
    /// </summary>
    private sealed class Grid
    {
        public readonly PowerState State = new();
        public readonly List<Network> Networks = new();
        public readonly List<Load> Loads = new();
        public readonly List<Supply> Supplies = new();
        public readonly List<Battery> Batteries = new();

        /// <summary>
        ///     Networks with no battery, which may lose and regain all their members.
        /// </summary>
        public readonly List<(Network Network, List<NodeId> Loads, List<NodeId> Supplies)> Plain = new();

        /// <summary>
        ///     Each battery with the network charging it and the network it discharges into.
        /// </summary>
        public readonly List<(Battery Battery, Network Charging, Network Discharging)> Links = new();

        private readonly System.Random _random = new(1);

        /// <param name="padEmptyNetworks">
        ///     Gives every network a disabled load, which adds nothing but has the solver visit all of them.
        /// </param>
        public Grid(bool padEmptyNetworks)
        {
            var leaves = AddNetworks(LeafNetworks);
            var middle = AddNetworks(MiddleNetworks);
            var top = AddNetworks(TopNetworks);
            AddNetworks(EmptyNetworks);

            foreach (var network in leaves)
            {
                AddLoad(network);
                AddLoad(network);
                if (_random.Next(3) == 0)
                    AddSupply(network);
                Plain.Add((network, new(network.Loads), new(network.Supplies)));
            }

            for (var i = 0; i < middle.Count; i++)
            {
                AddSupply(middle[i]);
                AddBattery(middle[i], leaves[i]);
                Plain.RemoveAll(entry => entry.Network == leaves[i]);
            }

            for (var i = 0; i < top.Count; i++)
            {
                AddSupply(top[i]);
                AddBattery(top[i], middle[i]);
                AddBattery(top[i], middle[i + TopNetworks]);
            }

            if (!padEmptyNetworks)
                return;

            foreach (var network in Networks)
            {
                var dummy = new Load { Enabled = false };
                State.Loads.Allocate(out dummy.Id) = dummy;
                network.Loads.Add(dummy.Id);
            }
        }

        public void TogglePlain(int index)
        {
            var (network, loads, supplies) = Plain[index];
            var had = network.Loads.Contains(loads[0]);
            foreach (var id in loads)
            {
                if (had)
                    network.Loads.Remove(id);
                else
                    network.Loads.Add(id);
            }

            foreach (var id in supplies)
            {
                if (had)
                    network.Supplies.Remove(id);
                else
                    network.Supplies.Add(id);
            }
        }

        public void ToggleLink(int index)
        {
            var (battery, charging, discharging) = Links[index];
            if (charging.BatteryLoads.Remove(battery.Id))
            {
                discharging.BatterySupplies.Remove(battery.Id);
                battery.LinkedNetworkCharging = default;
                battery.LinkedNetworkDischarging = default;
                return;
            }

            Link(battery, charging, discharging);
        }

        private List<Network> AddNetworks(int count)
        {
            var added = new List<Network>(count);
            for (var i = 0; i < count; i++)
            {
                var network = new Network();
                State.Networks.Allocate(out network.Id) = network;
                Networks.Add(network);
                added.Add(network);
            }

            return added;
        }

        private float Between(float low, float high)
        {
            return low + (high - low) * _random.NextSingle();
        }

        private void AddLoad(Network network)
        {
            var load = new Load
            {
                DesiredPower = Between(0, 500),
                Enabled = _random.Next(10) != 0,
                Paused = _random.Next(20) == 0,
            };
            State.Loads.Allocate(out load.Id) = load;
            network.Loads.Add(load.Id);
            Loads.Add(load);
        }

        private void AddSupply(Network network)
        {
            var supply = new Supply
            {
                MaxSupply = Between(100, 5000),
                SupplyRampRate = Between(10, 2000),
                SupplyRampTolerance = Between(10, 2000),
                Enabled = _random.Next(10) != 0,
            };
            State.Supplies.Allocate(out supply.Id) = supply;
            network.Supplies.Add(supply.Id);
            Supplies.Add(supply);
        }

        private void AddBattery(Network charging, Network discharging)
        {
            var battery = new Battery
            {
                Capacity = Between(1000, 100000),
                MaxChargeRate = Between(100, 5000),
                MaxSupply = Between(100, 5000),
                SupplyRampRate = Between(10, 2000),
                SupplyRampTolerance = Between(10, 2000),
                Efficiency = Between(0.5f, 1f),
            };
            battery.CurrentStorage = Between(0, battery.Capacity);
            State.Batteries.Allocate(out battery.Id) = battery;
            Batteries.Add(battery);
            Links.Add((battery, charging, discharging));
            Link(battery, charging, discharging);
        }

        private static void Link(Battery battery, Network charging, Network discharging)
        {
            charging.BatteryLoads.Add(battery.Id);
            discharging.BatterySupplies.Add(battery.Id);
            battery.LinkedNetworkCharging = charging.Id;
            battery.LinkedNetworkDischarging = discharging.Id;
        }
    }
}
