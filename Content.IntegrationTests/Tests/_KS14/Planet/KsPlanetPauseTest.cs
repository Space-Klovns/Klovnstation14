#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server.Shuttles.Events;
using Content.Shared._KS14.CCVar;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     A planet nobody is on is paused, freezing what was left there, and wakes when someone comes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetSystem))]
public sealed class KsPlanetPauseTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPauseItem

- type: ksPlanet
  id: KsTestPausePlanet
  size: 128,128
  baseTile: FloorSnow
";

    private async Task<EntityUid> MakePlanetAsync()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        EntityUid planet = default;

        await server.WaitPost(() =>
        {
            planet = planets.CreatePlanet("KsTestPausePlanet", seed: 3);
            planets.GetTerrain(planet);
        });

        return planet;
    }

    private async Task RunSecondsAsync(float seconds)
    {
        var tickRate = Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) MathF.Ceiling(seconds * tickRate));
    }

    private bool Paused(EntityUid planet) => Pair.Server.System<SharedMapSystem>().IsPaused(planet);

    private MapId MapOf(EntityUid planet) => Pair.Server.EntMan.GetComponent<TransformComponent>(planet).MapID;

    [Test]
    public async Task EmptyPlanetFreezesAndWakes()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        var planet = await MakePlanetAsync();
        var transform = server.System<SharedTransformSystem>();
        EntityUid viewer = default, left = default;

        await server.WaitAssertion(() => Assert.That(Paused(planet), "laid out with nobody there, it waits paused"));

        await server.WaitPost(() =>
        {
            viewer = server.EntMan.SpawnEntity(null, new MapCoordinates(new Vector2(0.5f, 0.5f), MapOf(planet)));
            server.EntMan.EnsureComponent<EyeComponent>(viewer);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewer);
        });
        await RunSecondsAsync(0.5f);

        await server.WaitPost(() => left = server.EntMan.SpawnEntity("KsTestPauseItem", new MapCoordinates(new Vector2(3.5f, 3.5f), MapOf(planet))));
        await server.WaitAssertion(() =>
        {
            Assert.That(Paused(planet), Is.False, "a viewer wakes it");
            Assert.That(server.EntMan.GetComponent<MetaDataComponent>(left).EntityPaused, Is.False);
        });

        var elsewhere = await Pair.CreateTestMap();
        await server.WaitPost(() => transform.SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(2f);

        await server.WaitAssertion(() =>
        {
            Assert.That(Paused(planet), "empty, it pauses");
            Assert.That(server.EntMan.GetComponent<MetaDataComponent>(left).EntityPaused, "and what was left there freezes");
        });

        await server.WaitPost(() => transform.SetMapCoordinates(viewer, new MapCoordinates(new Vector2(0.5f, 0.5f), MapOf(planet))));
        await RunSecondsAsync(0.5f);

        await server.WaitAssertion(() =>
        {
            Assert.That(Paused(planet), Is.False, "coming back wakes it");
            Assert.That(server.EntMan.GetComponent<MetaDataComponent>(left).EntityPaused, Is.False);
        });
    }

    /// <summary>
    ///     The round's planet holds the station, which keeps running whoever is watching.
    /// </summary>
    [Test]
    public async Task PlanetWithAStationNeverPauses()
    {
        var server = Pair.Server;
        var map = server.System<SharedMapSystem>();
        EntityUid planet = default;

        await server.WaitPost(() =>
        {
            var mapUid = map.CreateMap(out var mapId);
            var station = map.CreateGridEntity(mapId);
            map.SetTile(station, Vector2i.Zero, new Tile(1));
            server.EntMan.AddComponent<StationMemberComponent>(station.Owner);

            var planets = server.System<KsPlanetSystem>();
            planets.MakePlanet(mapUid, "KsTestPausePlanet", seed: 3);
            planets.GetTerrain(mapUid);
            planet = mapUid;
        });

        await RunSecondsAsync(1f);
        await server.WaitAssertion(() => Assert.That(Paused(planet), Is.False));
    }

    /// <summary>
    ///     A planet made not to pause when empty, as an expedition's is, keeps running with nobody there; the same planet
    ///         made the ordinary way pauses.
    /// </summary>
    [Test]
    public async Task PlanetMadeNotToPauseKeepsRunning()
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        EntityUid kept = default, ordinary = default;

        await server.WaitPost(() =>
        {
            kept = planets.CreatePlanet("KsTestPausePlanet", seed: 3, pauseWhenEmpty: false);
            ordinary = planets.CreatePlanet("KsTestPausePlanet", seed: 3);
        });

        await RunSecondsAsync(1f);
        await server.WaitAssertion(() =>
        {
            Assert.That(Paused(ordinary), "the ordinary one pauses");
            Assert.That(Paused(kept), Is.False, "the one made not to keeps running");
        });
    }

    [Test]
    public async Task ShuttleHeadingThereWakesIt()
    {
        var server = Pair.Server;
        var planet = await MakePlanetAsync();
        await server.WaitAssertion(() => Assert.That(Paused(planet)));

        await server.WaitPost(() =>
        {
            var ev = new FTLStartedEvent(EntityUid.Invalid, new EntityCoordinates(planet, Vector2.Zero), null, Matrix3x2.Identity, Angle.Zero);
            server.EntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        });

        await server.WaitAssertion(() => Assert.That(Paused(planet), Is.False, "an FTL towards it wakes it"));
    }

    /// <summary>
    ///     A planet woken for a shuttle runs while it is on its way, and once nothing is coming after all, or it has
    ///         come and left nobody there, pauses again.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WokenWithNobodyComingItPausesAgain(bool lands)
    {
        var server = Pair.Server;
        var planet = await MakePlanetAsync();
        EntityUid shuttle = default;

        await server.WaitPost(() =>
        {
            var target = new EntityCoordinates(planet, Vector2.Zero);
            shuttle = server.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            server.EntMan.AddComponent<FTLComponent>(shuttle).TargetCoordinates = target;
            var ev = new FTLStartedEvent(shuttle, target, null, Matrix3x2.Identity, Angle.Zero);
            server.EntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        });

        // The control: longer than it takes to pause again below.
        await RunSecondsAsync(5f);
        await server.WaitAssertion(() => Assert.That(Paused(planet), Is.False, "it keeps running while the shuttle is on its way"));

        await server.WaitPost(() => server.EntMan.DeleteEntity(shuttle));

        if (lands)
        {
            // Paused before the landing, which unpauses the map by itself.
            await PauseAgainAsync(planet, "the shuttle gone");
            await server.WaitPost(() =>
            {
                server.System<SharedMapSystem>().SetPaused(planet, false);
                var ev = new FTLCompletedEvent(shuttle, planet);
                server.EntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
            });
        }

        await PauseAgainAsync(planet, lands ? "landed with nobody aboard" : "the shuttle gone");
    }

    /// <summary>
    ///     A shuttle settling on the planet, or about to leave it, needs it running, wherever it is headed.
    /// </summary>
    [Test]
    public async Task ShuttleStillFlyingOnItKeepsItRunning()
    {
        var server = Pair.Server;
        var planet = await MakePlanetAsync();
        EntityUid shuttle = default;

        await server.WaitPost(() =>
        {
            shuttle = server.EntMan.SpawnEntity(null, new MapCoordinates(Vector2.Zero, MapOf(planet)));
            server.EntMan.AddComponent<FTLComponent>(shuttle);
            server.System<SharedMapSystem>().SetPaused(planet, false);
            var ev = new FTLCompletedEvent(shuttle, planet);
            server.EntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        });

        // The control: longer than it takes to pause below.
        await RunSecondsAsync(5f);
        await server.WaitAssertion(() => Assert.That(Paused(planet), Is.False, "it keeps running while the shuttle is on it"));

        await server.WaitPost(() => server.EntMan.RemoveComponent<FTLComponent>(shuttle));
        await PauseAgainAsync(planet, "the shuttle settled");
    }

    private async Task PauseAgainAsync(EntityUid planet, string when)
    {
        for (var second = 0; second < 5; second++)
        {
            await RunSecondsAsync(1f);

            if (Paused(planet))
                return;
        }

        Assert.Fail($"with {when}, the empty planet pauses again");
    }
}
