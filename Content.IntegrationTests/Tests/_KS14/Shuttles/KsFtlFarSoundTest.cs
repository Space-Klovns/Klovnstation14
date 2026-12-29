#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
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
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using YamlDotNet.RepresentationModel;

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
    private const string DefaultDepartPath = "/Audio/_KS14/Effects/Shuttle/ftl_depart_distant.ogg";
    private const string DefaultArrivePath = "/Audio/_KS14/Effects/Shuttle/ftl_arrive_distant.ogg";
    private static readonly Vector2 Range = new(10f, 60f);
    private static readonly Vector2 ArrivalOverrideRange = new(12f, 70f);
    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId _overrideProfile = "KsTestFtlFarSoundOverride";
    private readonly EntProtoId _noDepartureProfile = "KsTestFtlFarSoundNoDeparture";
    private readonly EntProtoId _noArrivalProfile = "KsTestFtlFarSoundNoArrival";
    private readonly EntProtoId _silentProfile = "KsTestFtlFarSoundSilent";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: KsTestFtlFarSoundOverride
  components:
  - type: KsFtlFarSound
    departure:
      sound:
        path: {DepartPath}
      range: 10, 60
    arrival:
      sound:
        path: {ArrivePath}
      range: 12, 70

- type: entity
  id: KsTestFtlFarSoundNoDeparture
  components:
  - type: KsFtlFarSound
    departure: null

- type: entity
  id: KsTestFtlFarSoundNoArrival
  components:
  - type: KsFtlFarSound
    arrival: null

- type: entity
  id: KsTestFtlFarSoundSilent
  components:
  - type: KsFtlFarSound
    silent: true
";

    private sealed record Setup(TestMapData Origin, TestMapData Target, EntityUid Observer, float Radius);

    private async Task<Setup> MakeSetup(
        float observerOffsetFromHull,
        bool targetMap,
        bool silent = false,
        Vector2? range = null,
        Vector2i? hullSize = null,
        EntProtoId? profile = null,
        bool noComponent = false)
    {
        range ??= Range;
        var origin = await Pair.CreateTestMap();
        var target = await Pair.CreateTestMap();
        var radius = 0f;
        var observer = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            if (hullSize is { } size)
            {
                var mapSystem = SEntMan.System<SharedMapSystem>();
                for (var x = 0; x < size.X; x++)
                {
                    for (var y = 0; y < size.Y; y++)
                        mapSystem.SetTile(origin.Grid.Owner, origin.Grid.Comp, new Vector2i(x, y), new Tile(1));
                }
            }

            var grid = SEntMan.GetComponent<MapGridComponent>(origin.Grid);
            var extents = grid.LocalAABB.Extents;
            radius = MathF.Max(extents.X, extents.Y);
            var centre = SEntMan.System<SharedTransformSystem>().GetWorldPosition(origin.Grid) + grid.LocalAABB.Center;

            if (profile is { } profileId)
            {
                var profileUid = SEntMan.SpawnEntity(profileId, MapCoordinates.Nullspace);
                var profileComponent = SEntMan.GetComponent<KsFtlFarSoundComponent>(profileUid);
                SEntMan.CopyComponent(profileUid, origin.Grid.Owner, profileComponent);
                SEntMan.DeleteEntity(profileUid);
            }
            else if (!noComponent)
            {
                var far = SEntMan.AddComponent<KsFtlFarSoundComponent>(origin.Grid);
                far.Silent = silent;
                far.Departure = new FarSoundData { Sound = new SoundPathSpecifier(DepartPath), Range = range.Value };
                far.Arrival = new FarSoundData { Sound = new SoundPathSpecifier(ArrivePath), Range = range.Value };
            }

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

    // The client has to keep up: once it is over 20 ticks behind, the server logs an error for any mob it no longer
    //     controls whose alerts changed.
    private async Task RunUntilFtlDone(Setup setup)
    {
        for (var i = 0; i < 600 && SEntMan.HasComponent<FTLComponent>(setup.Origin.Grid); i++)
            await Pair.RunTicksSync(1);
    }

    [Test]
    public async Task DepartureIsHeardFarAndStaysOnTheOriginMap()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: false);
        await StartFtl(setup);
        await Pair.RunTicksSync(1);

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
            await Pair.RunTicksSync(1);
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
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DepartPath), Is.Empty));
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task NoFarSoundOnAnotherMap()
    {
        // observer stands on the target map; the departure is on the origin map
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: true);
        await StartFtl(setup);
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DepartPath), Is.Empty));
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task SilentShuttleMakesNoFarSound()
    {
        var setup = await MakeSetup(observerOffsetFromHull: (Range.X + Range.Y) / 2f, targetMap: false, silent: true);
        await StartFtl(setup);
        await Pair.RunTicksSync(2);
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
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            var grid = SEntMan.GetComponent<MapGridComponent>(setup.Origin.Grid);
            var extents = grid.LocalAABB.Extents;
            var radius = MathF.Max(extents.X, extents.Y);
            Assert.That(radius, Is.GreaterThan(setup.Radius), "the hull grew");
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1));
            Assert.That(audio[0].Comp.Params.MaxDistance, Is.EqualTo(Range.Y + radius).Within(0.01f));
        });
        await RunUntilFtlDone(setup);
    }

    /// <summary>
    ///     The normal grid audio reaches DefaultSoundRange past the hull's wider side. On a non-square hull the old
    ///         half-diagonal offset started far sound later and left a silent band just past the normal sound.
    /// </summary>
    [Test]
    public async Task FarSoundStartsAtNormalReachOnANonSquareHull()
    {
        var range = new Vector2(SharedAudioSystem.DefaultSoundRange, 60f);
        var setup = await MakeSetup(
            observerOffsetFromHull: SharedAudioSystem.DefaultSoundRange + 0.25f,
            targetMap: false,
            range: range,
            hullSize: new Vector2i(20, 10));
        Assert.That(setup.Radius, Is.EqualTo(10f).Within(0.01f), "setup: wider side of a 20x10 hull");
        await StartFtl(setup);
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1),
                "an observer just outside normal audio reach should hear the far sound, with no silent band");
        });
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task PrototypeOverridesReplaceDefaultDepartureAndRange()
    {
        var setup = await MakeSetup(
            observerOffsetFromHull: (Range.X + Range.Y) / 2f,
            targetMap: false,
            profile: _overrideProfile);
        await StartFtl(setup);
        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioWith(DefaultDepartPath), Is.Empty, "the default departure is replaced");
            var audio = AudioWith(DepartPath);
            Assert.That(audio, Has.Count.EqualTo(1), "the YAML departure plays");
            Assert.That(audio[0].Comp.Params.MaxDistance, Is.EqualTo(Range.Y + setup.Radius).Within(0.01f), "with its own range");
            Assert.That(audio[0].Comp.Params.ReferenceDistance, Is.EqualTo(Range.X + setup.Radius).Within(0.01f));
        });
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task PrototypeOverridesReplaceDefaultArrivalAndRange()
    {
        var setup = await MakeSetup(
            observerOffsetFromHull: (ArrivalOverrideRange.X + ArrivalOverrideRange.Y) / 2f,
            targetMap: true,
            profile: _overrideProfile);
        await StartFtl(setup);
        await RunUntilFtlDone(setup);

        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioWith(DefaultArrivePath), Is.Empty, "the default arrival is replaced");
            var audio = AudioWith(ArrivePath);
            Assert.That(audio, Has.Count.EqualTo(1), "the YAML arrival plays");
            Assert.That(audio[0].Comp.Params.MaxDistance, Is.EqualTo(ArrivalOverrideRange.Y + setup.Radius).Within(0.01f));
            Assert.That(audio[0].Comp.Params.ReferenceDistance, Is.EqualTo(ArrivalOverrideRange.X + setup.Radius).Within(0.01f));
        });
    }

    [Test]
    public async Task SilentLoadedFromYamlMakesNoDefaultFarSound()
    {
        var setup = await MakeSetup(
            observerOffsetFromHull: (Range.X + Range.Y) / 2f,
            targetMap: false,
            profile: _silentProfile);
        await StartFtl(setup);
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioWith(DefaultDepartPath), Is.Empty, "a YAML silent shuttle plays no default departure");
            Assert.That(AudioWith(DepartPath), Is.Empty);
        });
        await RunUntilFtlDone(setup);
    }

    [Test]
    public async Task OverrideRangeIsStillValidatedWhenReadFromYaml()
    {
        var serializationManager = Server.ResolveDependency<ISerializationManager>();
        await Server.WaitAssertion(() =>
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader($@"
sound:
  path: {ArrivePath}
range: 70, 60
"));
            var node = yaml.Documents[0].RootNode.ToDataNode();
            Assert.Throws<InvalidOperationException>(() => serializationManager.Read<FarSoundData>(node, notNullableOverride: true),
                "an override range with a higher minimum than maximum must still be rejected");
        });
    }

    [Test]
    public async Task NoComponentPlaysTheDefaultDepartureAndArrival()
    {
        var offset = SharedAudioSystem.DefaultSoundRange + 10f;
        var departure = await MakeSetup(observerOffsetFromHull: offset, targetMap: false, noComponent: true);
        await StartFtl(departure);
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioWith(DefaultDepartPath), Has.Count.EqualTo(1), "the default departure plays without the component");
            Assert.That(AudioWith(DepartPath), Is.Empty, "no component names the test's own departure sound");
        });
        await RunUntilFtlDone(departure);
        for (var i = 0; i < 1800 && AudioWith(DefaultArrivePath).Count > 0; i++)
            await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DefaultArrivePath), Is.Empty, "precondition: the first arrival's sound has ended"));

        var arrival = await MakeSetup(observerOffsetFromHull: offset, targetMap: true, noComponent: true);
        await StartFtl(arrival);
        // The default arrival is shorter than the FTL cooldown, so assert it as it lands instead of waiting for the
        //     cooldown to finish and the sound to expire.
        for (var i = 0; i < 600 && AudioWith(DefaultArrivePath).Count == 0; i++)
            await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioWith(DefaultArrivePath), Has.Count.EqualTo(1), "the default arrival plays without the component");
            Assert.That(AudioWith(ArrivePath), Is.Empty, "no component names the test's own arrival sound");
        });
    }

    [Test]
    public async Task NullDepartureAndArrivalDisableTheirDefaults()
    {
        var offset = SharedAudioSystem.DefaultSoundRange + 10f;
        var departure = await MakeSetup(observerOffsetFromHull: offset, targetMap: false, profile: _noDepartureProfile);
        await StartFtl(departure);
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DefaultDepartPath), Is.Empty, "a null departure disables the default departure"));
        await RunUntilFtlDone(departure);

        var arrival = await MakeSetup(observerOffsetFromHull: offset, targetMap: true, profile: _noArrivalProfile);
        await StartFtl(arrival);
        await RunUntilFtlDone(arrival);
        await Server.WaitAssertion(() => Assert.That(AudioWith(DefaultArrivePath), Is.Empty, "a null arrival disables the default arrival"));
    }
}
