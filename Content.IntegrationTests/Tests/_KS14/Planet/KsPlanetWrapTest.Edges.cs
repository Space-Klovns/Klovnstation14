#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Planet;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

public sealed partial class KsPlanetWrapTest
{
    [TestPrototypes]
    private const string EdgePrototypes = @"
- type: entity
  id: KsTestWrapLitWall
  components:
  - type: Occluder
  - type: PointLight
    radius: 5
";

    private static readonly EntProtoId Observer = "MobObserver";
    private static readonly ProtoId<TagPrototype> LoadingTag = "AllowBiomeLoading";

    /// <summary>
    ///     A plain ghost near an edge sees across it but streams nothing in, and is still put back once past the edge.
    ///         A ghost that may load, and a living viewer, at the same spot do stream it in.
    /// </summary>
    [Test]
    public async Task PlainGhostNearAnEdgeStreamsNothingIn()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        var mapSystem = server.System<SharedMapSystem>();
        var transformSystem = server.System<SharedTransformSystem>();
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        EntityUid planet = default, ghost = default;

        KsPlanetStatus Status() => planets.GetStatuses().Single(status => status.Map == planet);

        await server.WaitPost(() =>
        {
            planet = planets.CreatePlanet("KsTestWrapPlanet", seed: 1);
            var mapId = server.EntMan.GetComponent<TransformComponent>(planet).MapID;
            ghost = server.EntMan.SpawnEntity(Observer, new MapCoordinates(new Vector2(0.5f, -Edge + 2f), mapId));
            server.PlayerMan.SetAttachedEntity(Pair.Player!, ghost);
        });

        // Far more ticks than a region takes to be asked for: a loader is active from its first.
        await RunSecondsAsync(1f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Pair.Player!.ViewSubscriptions.Any(eye => server.EntMan.HasComponent<KsPlanetMirrorEyeComponent>(eye)),
                "the ghost still sees across the edge");
            Assert.That(mapSystem.IsPaused(planet), "a plain ghost near an edge leaves the planet paused");
            Assert.That(Status().Regions, Is.Zero, "and has no terrain built");
            Assert.That(Status().LoadedChunks, Is.Zero, "nor streamed in");
        });

        await server.WaitPost(() => transformSystem.SetWorldPosition(ghost, new Vector2(0.5f, -Edge - 5f)));
        await Pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(PositionOf(ghost).Y, Is.EqualTo(Edge - 5f).Within(0.01f), "a ghost past an edge is put back at the opposite one");
            Assert.That(mapSystem.IsPaused(planet), "without waking the planet");
        });

        // The same player's same eyes: whether they load follows the ghost.
        await server.WaitPost(() => server.System<TagSystem>().AddTag(ghost, LoadingTag));
        await RunSecondsAsync(1f);
        await server.WaitAssertion(() =>
        {
            Assert.That(mapSystem.IsPaused(planet), Is.False, "the control: a ghost that may load wakes it");
            Assert.That(IsStreamedIn(planet, new Vector2i(0, (int) Edge - 3)), "and streams in its own side");
            Assert.That(IsStreamedIn(planet, new Vector2i(0, (int) -Edge + 2)), "and what lies across the edge");
        });

        // By the other edge it gets an eye that loads from the start.
        await server.WaitPost(() => transformSystem.SetWorldPosition(ghost, new Vector2(0.5f, -Edge + 2f)));
        await Pair.RunTicksSync(2);

        // And a plain ghost again, as when a living player dies: neither it nor the eye it keeps holds anything in.
        await server.WaitPost(() => server.System<TagSystem>().RemoveTag(ghost, LoadingTag));

        for (var second = 0; second < 20 && !mapSystem.IsPaused(planet); second++)
        {
            await RunSecondsAsync(1f);
        }

        await server.WaitAssertion(() => Assert.That(mapSystem.IsPaused(planet), "left to a plain ghost, the planet empties and pauses"));
    }

    private bool IsStreamedIn(EntityUid planet, Vector2i tile)
    {
        var grid = Pair.Server.EntMan.GetComponent<MapGridComponent>(planet);
        return Pair.Server.System<SharedMapSystem>().TryGetTileRef(planet, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
    }
}
