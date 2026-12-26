#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.SurveillanceCamera;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Maps;
using Content.Shared.Materials.OreSilo;
using System.Numerics;
using Robust.Shared.Map.Components;
using Content.Server.Power.Components;
using Content.Shared.Power.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SurveillanceCamera;

/// <summary>
///     Every camera on a shipped map has a powered router for its subnet on its own grid.
/// </summary>
/// <remarks>
///     A pooled server keeps the maps of the tests before, at positions that overlap this one's, so each test looks only
///         at the map it loaded, and deletes it.
/// </remarks>
public sealed class KsMapCameraRouterTest : GameTest
{
    private readonly ProtoId<GameMapPrototype> _miraMap = "Mira";

    [TestCase("Box")]
    [TestCase("Mira")]
    [TestCase("Saltern")]
    public async Task EveryCameraHasAPoweredRouter(string mapProto)
    {
        var server = Server;
        var entMan = server.EntMan;
        var gameTicker = entMan.System<GameTicker>();

        var mapId = MapId.Nullspace;
        await server.WaitPost(() =>
        {
            var opts = DeserializationOptions.Default with { InitializeMaps = true };
            gameTicker.LoadGameMap(server.ProtoMan.Index(new ProtoId<GameMapPrototype>(mapProto)), out mapId, opts);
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

            var cameras = new List<string>();
            var cameraQuery = entMan.EntityQueryEnumerator<Content.Shared.SurveillanceCamera.Components.SurveillanceCameraComponent, DeviceNetworkComponent, TransformComponent>();
            while (cameraQuery.MoveNext(out var uid, out _, out var network, out var xform))
            {
                if (xform.MapID != mapId)
                    continue;

                // A camera still on the shared default frequency has not been given a subnet; wireless ones reach any grid.
                if (network.ReceiveFrequency == null || network.ReceiveFrequencyId == "SurveillanceCamera")
                    continue;

                var good = routers.Any(r => r.Frequency == (network.ReceiveFrequency ?? 0) && r.Grid == xform.GridUid && r.Powered && r.Active);
                if (!good)
                    cameras.Add($"{entMan.ToPrettyString(uid)} freq {network.ReceiveFrequency} grid {xform.GridUid}");
            }

            var unpowered = routers.Where(r => !r.Powered).Select(r => $"{entMan.ToPrettyString(r.Uid)} at {entMan.GetComponent<TransformComponent>(r.Uid).Coordinates}").ToList();
            Assert.That(unpowered, Is.Empty, $"unpowered camera routers on {mapProto}");

            Assert.That(cameras, Is.Empty, $"cameras with no powered router on {mapProto}");
        });

        await server.WaitPost(() => entMan.System<SharedMapSystem>().DeleteMap(mapId));
    }

    /// <summary>
    ///     Mira's cargo lathes have an ore silo within reach, on a real floor tile.
    /// </summary>
    [Test]
    public async Task MiraCargoHasAnOreSilo()
    {
        var server = Server;
        var entMan = server.EntMan;
        var gameTicker = entMan.System<GameTicker>();
        var mapSystem = entMan.System<SharedMapSystem>();

        var mapId = MapId.Nullspace;
        await server.WaitPost(() =>
        {
            var opts = DeserializationOptions.Default with { InitializeMaps = true };
            gameTicker.LoadGameMap(server.ProtoMan.Index(_miraMap), out mapId, opts);
        });
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var transformSystem = entMan.System<SharedTransformSystem>();
            // The cargo lathe is the one next to the supply camera router.
            var supplyRouter = entMan.EntityQueryEnumerator<SurveillanceCameraRouterComponent, TransformComponent>();
            Vector2? routerPosition = null;
            while (supplyRouter.MoveNext(out var uid, out var router, out var xform))
            {
                if (xform.MapID == mapId && router.SubnetFrequencyId == "SurveillanceCameraSupply")
                    routerPosition = transformSystem.GetWorldPosition(uid);
            }

            Assert.That(routerPosition, Is.Not.Null);

            var lathes = new List<EntityUid>();
            var lathe = entMan.EntityQueryEnumerator<Content.Shared.Lathe.LatheComponent, OreSiloClientComponent, TransformComponent>();
            while (lathe.MoveNext(out var uid, out _, out _, out var xform))
            {
                if (xform.MapID == mapId && (transformSystem.GetWorldPosition(uid) - routerPosition!.Value).Length() < 15f)
                    lathes.Add(uid);
            }

            Assert.That(lathes, Is.Not.Empty, "no cargo lathe found to test against");

            var silos = new List<EntityUid>();
            var silo = entMan.EntityQueryEnumerator<OreSiloComponent, TransformComponent>();
            while (silo.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.MapID != mapId || !xform.Anchored || xform.GridUid is not { } gridUid || !mapSystem.TryGetTileRef(gridUid, entMan.GetComponent<MapGridComponent>(gridUid), xform.Coordinates, out var tile) || tile.Tile.IsEmpty)
                    continue;

                silos.Add(uid);
            }

            foreach (var latheUid in lathes)
            {
                var near = silos.Any(s => (transformSystem.GetWorldPosition(s) - transformSystem.GetWorldPosition(latheUid)).Length() < 6f);
                Assert.That(near, Is.True, $"{entMan.ToPrettyString(latheUid)} has no ore silo within 6 tiles");
            }
        });

        await server.WaitPost(() => mapSystem.DeleteMap(mapId));
    }
}
