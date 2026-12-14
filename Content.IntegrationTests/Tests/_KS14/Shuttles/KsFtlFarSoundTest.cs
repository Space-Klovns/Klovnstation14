#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Shuttles.FarSound;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Shared._KS14.FarSound;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Shuttles;

/// <summary>
///     Far sounds for FTL departure and arrival: static where the shuttle was or landed, heard only past the normal
///     sound's reach, measured from the hull, and on space maps too (the test maps have no atmosphere).
/// </summary>
[TestFixture]
public sealed class KsFtlFarSoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string DepartPath = "/Audio/_KS14/Effects/tank_explosion_distant.ogg";
    private const string ArrivePath = "/Audio/_KS14/Effects/firealarm_distant.ogg";
    private static readonly Vector2 Range = new(10f, 60f);
    private static readonly EntProtoId Human = "MobHuman";

    private sealed record Setup(TestMapData Origin, TestMapData Target, EntityUid Observer, float Radius);

    private async Task<Setup> MakeSetup(float observerOffsetFromHull, bool targetMap, bool silent = false)
    {
        var origin = await Pair.CreateTestMap();
        var target = await Pair.CreateTestMap();
        var radius = 0f;
        var observer = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var grid = SEntMan.GetComponent<MapGridComponent>(origin.Grid);
            radius = grid.LocalAABB.Size.Length() / 2f;
            var centre = SEntMan.System<SharedTransformSystem>().GetWorldPosition(origin.Grid) + grid.LocalAABB.Center;

            var far = SEntMan.AddComponent<KsFtlFarSoundComponent>(origin.Grid);
            far.Silent = silent;
            far.Departure = new FarSoundData { Sound = new SoundPathSpecifier(DepartPath), Range = Range };
            far.Arrival = new FarSoundData { Sound = new SoundPathSpecifier(ArrivePath), Range = Range };

            // The observer stands on the map the sound is for: the target for an arrival, else where the shuttle starts.
            var map = targetMap ? target : origin;
            var position = targetMap ? Vector2.Zero : centre;
            observer = SEntMan.SpawnEntity(Human, new EntityCoordinates(map.MapUid, position + new Vector2(radius + observerOffsetFromHull, 0f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, observer);
        });
        await RunUntilSynced();
        return new Setup(origin, target, observer, radius);
    }

    private async Task StartFtl(Setup setup)
    {
        await Server.WaitPost(() =>
        {
            var shuttleSystem = SEntMan.System<ShuttleSystem>();
            shuttleSystem.FTLToCoordinates(
                setup.Origin.Grid,
                SEntMan.GetComponent<ShuttleComponent>(setup.Origin.Grid),
                new EntityCoordinates(setup.Target.MapUid, Vector2.Zero),
                Angle.Zero,
                startupTime: 0.2f,
                hyperspaceTime: 0.2f);
        });
    }

    private List<(EntityUid Uid, AudioComponent Comp)> AudioWith(string path)
    {
        var result = new List<(EntityUid, AudioComponent)>();
        var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.FileName == path)
                result.Add((uid, comp));
        }

        return result;
    }

    private async Task RunUntilFtlDone(Setup setup)
    {
        for (var i = 0; i < 600 && SEntMan.HasComponent<FTLComponent>(setup.Origin.Grid); i++)
            await Server.WaitRunTicks(1);
    }

    [Test]
    public async Task DepartureIsHeardFarAndStaysOnTheOriginMap()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: false);
        await StartFtl(setup);
        await Server.WaitRunTicks(1);

        await Server.WaitAssertion(() =>
        {
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1), "one departure far sound");
            var xform = SEntMan.GetComponent<TransformComponent>(audio[0].Uid);
            Assert.That(xform.ParentUid, Is.EqualTo(setup.Origin.MapUid), "static on the origin map, not on the shuttle");
            Assert.That(audio[0].Comp.Params.MaxDistance, Is.EqualTo(Range.Y + setup.Radius).Within(0.01f), "range is past the hull");
            Assert.That(audio[0].Comp.Params.ReferenceDistance, Is.EqualTo(Range.X + setup.Radius).Within(0.01f));
        });

        // After the jump the shuttle is gone from this map; the sound must not have gone with it.
        await Server.WaitPost(() => { });
        for (var i = 0; i < 600 && SEntMan.GetComponent<FTLComponent>(setup.Origin.Grid).State == FTLState.Starting; i++)
            await Server.WaitRunTicks(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(setup.Origin.Grid).MapUid, Is.Not.EqualTo(setup.Origin.MapUid), "the shuttle jumped");
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1));
            Assert.That(SEntMan.GetComponent<TransformComponent>(audio[0].Uid).ParentUid, Is.EqualTo(setup.Origin.MapUid));
        });
    }

    [Test]
    public async Task ArrivalIsHeardFarOnTheTargetMap()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: true);
        await StartFtl(setup);
        await RunUntilFtlDone(setup);

        await Server.WaitAssertion(() =>
        {
            var audio = AudioWith(ArrivePath);
            Assert.That(audio, Has.Count.EqualTo(1), "one arrival far sound");
            Assert.That(SEntMan.GetComponent<TransformComponent>(audio[0].Uid).ParentUid, Is.EqualTo(setup.Target.MapUid));
        });
    }

    [Test]
    public async Task NoFarSoundWithinTheNormalSoundsReach()
    {
        var setup = await MakeSetup(observerOffsetFromHull: Range.X / 2f, targetMap: false);
        await StartFtl(setup);
        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DepartPath), Is.Empty));
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task NoFarSoundOnAnotherMap()
    {
        // observer stands on the target map; the departure is on the origin map
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: true);
        await StartFtl(setup);
        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DepartPath), Is.Empty));
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task SilentShuttleMakesNoFarSound()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: false, silent: true);
        await StartFtl(setup);
        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DepartPath), Is.Empty));
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task RangeFollowsTheHullSize()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: false);
        await Server.WaitPost(() =>
        {
            // a bigger hull on the same data hears further
            var grid = setup.Origin.Grid;
            var mapGrid = SEntMan.GetComponent<MapGridComponent>(grid);
            var tileSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 10; x < 20; x++)
                tileSystem.SetTile(grid, mapGrid, new Vector2i(x, 0), new Tile(1));
        });
        await StartFtl(setup);
        await Server.WaitRunTicks(1);
        await Server.WaitAssertion(() =>
        {
            var grid = SEntMan.GetComponent<MapGridComponent>(setup.Origin.Grid);
            var radius = grid.LocalAABB.Size.Length() / 2f;
            Assert.That(radius, Is.GreaterThan(setup.Radius), "the hull grew");
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1));
            Assert.That(audio[0].Comp.Params.MaxDistance, Is.EqualTo(Range.Y + radius).Within(0.01f));
        });
        await RunUntilFtlDone(setup);
    }
}
