#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.SurveillanceCamera;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Lathe;
using Content.Shared.Maps;
using Content.Shared.Materials.OreSilo;
using Robust.Shared.Map.Components;
using Content.Server.Power.Components;
using Content.Shared.Power.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SurveillanceCamera;

/// <summary>
///     Every camera on a shipped map has a powered router for its subnet on its own grid. Mira's cargo silo is checked on the
///         way, as loading and powering a station is what takes the time.
/// </summary>
/// <remarks>
///     A pooled server keeps the maps of the tests before, at positions that overlap this one's, so each test looks only
///         at the map it loaded, and deletes it.
/// </remarks>
public sealed class KsMapCameraRouterTest : GameTest
{
    private const string MiraMap = "Mira";

    /// <summary>
    ///     How far from the supply cameras' router a lathe still counts as cargo's, in tiles.
    /// </summary>
    private const float CargoRadius = 15f;

    /// <summary>
    ///     How far from its lathe a silo still counts as cargo's, in tiles. Science's is over 20 away.
    /// </summary>
    private const float SiloRadius = 6f;

    [TestCase("Box")]
    [TestCase(MiraMap)]
    [TestCase("Saltern")]
    public async Task EveryCameraHasAPoweredRouter(string mapProto)
    {
        var server = Server;
        var entMan = server.EntMan;
        var gameTicker = entMan.System<GameTicker>();

        var mapId = MapId.Nullspace;
        await server.WaitPost(() =>
        {
            // Initialised once its station exists, as a round does: a planet map (Saltern) that is initialised without one
            //      pauses itself, and the queries below find nothing on a paused map.
            gameTicker.LoadGameMap(server.ProtoMan.Index(new ProtoId<GameMapPrototype>(mapProto)), out mapId);
            entMan.System<SharedMapSystem>().InitializeMap(mapId);
        });
        await Pair.RunTicksSync(600);

        await server.WaitAssertion(() =>
        {
            var routers = new List<(EntityUid Uid, uint Frequency, EntityUid? Grid, bool Active, bool Powered)>();
            var routerQuery = entMan.EntityQueryEnumerator<SurveillanceCameraRouterComponent, TransformComponent>();
            while (routerQuery.MoveNext(out var uid, out var router, out var xform))
            {
                if (xform.MapID != mapId)
                    continue;

                entMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var power);
                routers.Add((uid, router.SubnetFrequency, xform.GridUid, router.Active, power?.Powered ?? false));
            }

            var cameraCount = 0;
            var cameras = new List<string>();
            var cameraQuery = entMan.EntityQueryEnumerator<Content.Shared.SurveillanceCamera.Components.SurveillanceCameraComponent, DeviceNetworkComponent, TransformComponent>();
            while (cameraQuery.MoveNext(out var uid, out _, out var network, out var xform))
            {
                if (xform.MapID != mapId)
                    continue;

                // A camera still on the shared default frequency has not been given a subnet; wireless ones reach any grid.
                if (network.ReceiveFrequency == null || network.ReceiveFrequencyId == "SurveillanceCamera")
                    continue;

                cameraCount++;
                var good = routers.Any(r => r.Frequency == (network.ReceiveFrequency ?? 0) && r.Grid == xform.GridUid && r.Powered && r.Active);
                if (!good)
                    cameras.Add($"{entMan.ToPrettyString(uid)} freq {network.ReceiveFrequency} grid {xform.GridUid}");
            }

            Assert.That(routers, Is.Not.Empty, $"precondition: {mapProto} has camera routers");
            var unpowered = routers.Where(r => !r.Powered).Select(r => $"{entMan.ToPrettyString(r.Uid)} at {entMan.GetComponent<TransformComponent>(r.Uid).Coordinates}").ToList();
            Assert.That(unpowered, Is.Empty, $"unpowered camera routers on {mapProto}");

            Assert.That(cameraCount, Is.GreaterThan(0), $"precondition: {mapProto} has cameras on a subnet");
            Assert.That(cameras, Is.Empty, $"cameras with no powered router on {mapProto}");

            if (mapProto == MiraMap)
                AssertCargoHasAnOreSilo(mapId);
        });

        await server.WaitPost(() => entMan.System<SharedMapSystem>().DeleteMap(mapId));
    }

    /// <summary>
    ///     Mira's cargo lathes have an ore silo beside them (#443). Silos work at any distance, so the one in science
    ///         would hide its loss if this only asked whether the lathes can be fed.
    /// </summary>
    private void AssertCargoHasAnOreSilo(MapId mapId)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var oreSiloSystem = SEntMan.System<SharedOreSiloSystem>();

        // Cargo is where the supply cameras' router is.
        Vector2? cargoPosition = null;
        var routerQuery = SEntMan.EntityQueryEnumerator<SurveillanceCameraRouterComponent, TransformComponent>();
        while (routerQuery.MoveNext(out var uid, out var router, out var transformComponent))
        {
            if (transformComponent.MapID == mapId && router.SubnetFrequencyId == "SurveillanceCameraSupply")
                cargoPosition = transformSystem.GetWorldPosition(uid);
        }

        Assert.That(cargoPosition, Is.Not.Null, "precondition: Mira has a router for its supply cameras");
        var silos = new List<EntityUid>();
        var siloQuery = SEntMan.EntityQueryEnumerator<OreSiloComponent, TransformComponent>();
        while (siloQuery.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapID == mapId
                && transformComponent.Anchored
                && transformComponent.GridUid is { } gridUid
                && mapSystem.TryGetTileRef(gridUid, SEntMan.GetComponent<MapGridComponent>(gridUid), transformComponent.Coordinates, out var tileRef)
                && !tileRef.Tile.IsEmpty)
                silos.Add(uid);
        }

        var latheCount = 0;
        var latheQuery = SEntMan.EntityQueryEnumerator<OreSiloClientComponent, LatheComponent, TransformComponent>();
        while (latheQuery.MoveNext(out var uid, out _, out _, out var transformComponent))
        {
            var lathePosition = transformSystem.GetWorldPosition(uid);
            if (transformComponent.MapID != mapId || (lathePosition - cargoPosition!.Value).Length() >= CargoRadius)
                continue;

            latheCount++;
            var near = silos.Where(siloUid => (transformSystem.GetWorldPosition(siloUid) - lathePosition).Length() < SiloRadius).ToList();
            Assert.That(near, Is.Not.Empty, $"{SEntMan.ToPrettyString(uid)} in cargo has no ore silo on a floor tile beside it");
            Assert.That(near.Any(siloUid => oreSiloSystem.CanTransmitMaterials(siloUid, uid)), Is.True,
                $"the ore silo beside {SEntMan.ToPrettyString(uid)} in cargo can't feed it: is it powered?");
        }

        Assert.That(latheCount, Is.GreaterThan(0), "precondition: Mira's cargo has a lathe that can use an ore silo");
    }
}
