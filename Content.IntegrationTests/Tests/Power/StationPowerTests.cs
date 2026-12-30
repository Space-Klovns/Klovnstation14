using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Server.Power.Pow3r;
using Content.Shared.Maps;
using Content.Shared.Power.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.EntitySerialization;
using Robust.Server.GameObjects;

namespace Content.IntegrationTests.Tests.Power;

public sealed class StationPowerTests : GameTest
{
    /// <summary>
    /// How long the station should be able to survive on stored power if nothing is changed from round start.
    /// </summary>
    private const float MinimumPowerDurationSeconds = 10 * 60;

    // KS14: all game maps, minus Tiderfall - its planet biome unloads chunks mid-test and the
    // FloorWaterEntity IsDefault check trips the DebugOpt-only TimeOffsetSerializer assert
    private static readonly string[] GameMaps = PostMapInitTest.GameMaps.Where(map => map != "Tiderfall").ToArray();
    // private static readonly string[] GameMaps =
    // [
    //     "Bagel",
    //     "Box",
    //     // KS14: Removed elkridge
    //     "Fland",
    //     "Marathon",
    //     // KS14: Removed oasis
    //     "Packed",
    //     // KS14: Removed plasma, relic
    //     "Snowball",
    //     "Reach",
    //     // KS14: Removed exo

    //     "Saltern", // KS14: Added
    //     "Meta", // KS14: Added

    //     "Mira", // KS14: Added
    //     "Omega", // KS14: Added
    //     "Spire", // KS14: Added
    //     "Jellyfish", // KS14: Added

    //     "Wonderland", // KS14: Added

    //     "Frezon", // KS14: Added
    // ];

    public override PoolSettings PoolSettings => new()
    {
        Dirty = true,
    };

    [Explicit]
    [Test, TestCaseSource(nameof(GameMaps))]
    public async Task TestStationStartingPowerWindow(string mapProtoId)
    {
        var pair = Pair;
        var server = pair.Server;

        var entMan = server.EntMan;
        var protoMan = server.ProtoMan;
        var ticker = entMan.System<GameTicker>();
        var batterySys = entMan.System<BatterySystem>();

        // Load the map
        await server.WaitAssertion(() =>
        {
            Assert.That(protoMan.TryIndex<GameMapPrototype>(mapProtoId, out var mapProto));
            // KS14 start: initialised once its station exists, as a round does. A planet map (Saltern) initialised without
            //      one pauses itself, and the queries below find nothing on a paused map.
            // var opts = DeserializationOptions.Default with { InitializeMaps = true };
            // ticker.LoadGameMap(mapProto, out var mapId, opts);
            ticker.LoadGameMap(mapProto, out var mapId);
            entMan.System<MapSystem>().InitializeMap(mapId);
            // KS14 end
        });

        // Let powernet set up
        await server.WaitRunTicks(1);

        // Find the power network with the greatest stored charge in its batteries.
        // This keeps backup SMESes out of the calculation.
        var networks = new Dictionary<PowerState.Network, float>();
        var batteryQuery = entMan.EntityQueryEnumerator<PowerNetworkBatteryComponent, BatteryComponent, NodeContainerComponent>();
        while (batteryQuery.MoveNext(out var uid, out _, out var battery, out var nodeContainer))
        {
            if (!nodeContainer.Nodes.TryGetValue("output", out var node))
                continue;
            if (node.NodeGroup is not IBasePowerNet group)
                continue;
            networks.TryGetValue(group.NetworkNode, out var charge);
            var currentCharge = batterySys.GetCharge((uid, battery));
            networks[group.NetworkNode] = charge + currentCharge;
        }
        var totalStartingCharge = networks.MaxBy(n => n.Value).Value;

        // Find how much charge all the APC-connected devices would like to use per second.
        var totalAPCLoad = 0f;
        var receiverQuery = entMan.EntityQueryEnumerator<ApcPowerReceiverComponent>();
        while (receiverQuery.MoveNext(out _, out var receiver))
        {
            totalAPCLoad += receiver.Load;
        }

        // KS14 start
        Assert.That(networks, Is.Not.Empty, $"precondition: {mapProtoId} has batteries on a power network");
        Assert.That(totalAPCLoad, Is.GreaterThan(0f), $"precondition: {mapProtoId} has devices that use power");
        // KS14 end

        var estimatedDuration = totalStartingCharge / totalAPCLoad;
        var requiredStoredPower = totalAPCLoad * MinimumPowerDurationSeconds;
        Assert.Multiple(() =>
        {
            Assert.That(estimatedDuration, Is.GreaterThanOrEqualTo(MinimumPowerDurationSeconds),
                $"Initial power for {mapProtoId} does not last long enough! Needs at least {MinimumPowerDurationSeconds}s " +
                $"but estimated to last only {estimatedDuration}s!");
            Assert.That(totalStartingCharge, Is.GreaterThanOrEqualTo(requiredStoredPower),
                $"Needs at least {requiredStoredPower - totalStartingCharge} more stored power!");
        });
    }

    [Test, TestCaseSource(nameof(GameMaps))]
    public async Task TestApcLoad(string mapProtoId)
    {
        var pair = Pair;
        var server = pair.Server;

        var entMan = server.EntMan;
        var protoMan = server.ProtoMan;
        var ticker = entMan.System<GameTicker>();
        var xform = entMan.System<TransformSystem>();

        // Load the map
        var loadedMapId = Robust.Shared.Map.MapId.Nullspace; // KS14
        await server.WaitAssertion(() =>
        {
            Assert.That(protoMan.TryIndex<GameMapPrototype>(mapProtoId, out var mapProto));
            // KS14 start: initialised once its station exists, as a round does. A planet map (Saltern) initialised without
            //      one pauses itself, and the queries below find nothing on a paused map.
            // var opts = DeserializationOptions.Default with { InitializeMaps = true };
            // ticker.LoadGameMap(mapProto, out var mapId, opts);
            ticker.LoadGameMap(mapProto, out var mapId);
            entMan.System<MapSystem>().InitializeMap(mapId);
            loadedMapId = mapId;
            // KS14 end
        });

        // Wait long enough for power to ramp up, but before anything can trip
        await pair.RunSeconds(2);

        // Check that no APCs start overloaded
        var apcQuery = entMan.EntityQueryEnumerator<ApcComponent, PowerNetworkBatteryComponent>();
        // KS14 start: a map with no APCs passes, one that didn't load doesn't
        Assert.That(entMan.System<MapSystem>().GetAllGrids(loadedMapId).Any(), Is.True, $"precondition: {mapProtoId} loaded with a grid");
        var apcCount = 0;
        // KS14 end
        Assert.Multiple(() =>
        {
            while (apcQuery.MoveNext(out var uid, out var apc, out var battery))
            {
                // KS14 start
                if (xform.GetMapId(uid) == loadedMapId)
                    apcCount++;
                // KS14 end
                // Uncomment the following line to log starting APC load to the console
                //Console.WriteLine($"ApcLoad:{mapProtoId}:{uid}:{battery.CurrentSupply}");
                if (xform.TryGetMapOrGridCoordinates(uid, out var coord))
                {
                    Assert.That(apc.MaxLoad, Is.GreaterThanOrEqualTo(battery.CurrentSupply),
                            $"APC {uid} on {mapProtoId} ({coord.Value.X}, {coord.Value.Y}) is overloaded {battery.CurrentSupply} / {apc.MaxLoad}");
                }
                else
                {
                    Assert.That(apc.MaxLoad, Is.GreaterThanOrEqualTo(battery.CurrentSupply),
                            $"APC {uid} on {mapProtoId} is overloaded {battery.CurrentSupply} / {apc.MaxLoad}");
                }
            }
            // KS14 start: the query above skips a paused map, and this one doesn't. A few maps have no APC at all.
            var mappedApcCount = 0;
            var mappedApcQuery = entMan.AllEntityQueryEnumerator<ApcComponent>();
            while (mappedApcQuery.MoveNext(out var uid, out _))
            {
                if (xform.GetMapId(uid) == loadedMapId)
                    mappedApcCount++;
            }

            Assert.That(apcCount, Is.EqualTo(mappedApcCount), $"some APCs on {mapProtoId} were never checked");
            // KS14 end
        });
    }
}
