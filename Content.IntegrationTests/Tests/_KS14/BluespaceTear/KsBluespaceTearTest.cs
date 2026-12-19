#nullable enable
using System;
using System.Numerics;
using Content.Client._KS14.BluespaceTear;
using Content.Client._KS14.Graphics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Shared._KS14.BluespaceTear;
using Content.Shared._KS14.Extraction.Deployment;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.BluespaceTear;

/// <summary>
///     A bluespace tear is stamped with when it began, and the client puts its post-shader on the sprite, sized to the
///         tear, then takes it off once it has sealed, or when the tear goes first. A decoherence relocation leaves
///         one at each end. How it looks is not checked here.
/// </summary>
[TestFixture]
[TestOf(typeof(KsBluespaceTearVisualsSystem))]
public sealed class KsBluespaceTearTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBluespaceTear
  components:
  - type: Sprite
    layers:
    - sprite: _KS14/Effects/BluespaceTear/tear.rsi
      state: canvas
      map: [ enum.KsBluespaceTearLayers.Canvas ]
  - type: KsBluespaceTear
    duration: 0.5
    size: 2, 3
";

    // Not static: it only exists in the test YAML above.
    private readonly EntProtoId _tear = "KsTestBluespaceTear";

    private static readonly ProtoId<KsRaidTravelEffectsPrototype> DecoherenceEffects = "KsRaidTravelEffectsDecoherence";
    private static readonly EntProtoId MobPrototype = "MobHuman";

    private bool Tearing(EntityUid clientUid)
        => CEntMan.System<SpriteSystem>().HasPostShader((clientUid, CEntMan.GetComponent<SpriteComponent>(clientUid)), KsPostShaderIds.BluespaceTear);

    private int TicksFor(TimeSpan duration)
        => (int)Math.Ceiling(duration.TotalSeconds * Server.Timing.TickRate) + 3;

    [Test]
    public async Task TearOpensSizedAndSealsAfterItsDuration()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid tearUid = default;
        var spawnTime = TimeSpan.Zero;

        await Server.WaitPost(() =>
        {
            spawnTime = Server.Timing.CurTime;
            tearUid = SEntMan.SpawnAtPosition(_tear, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
        });
        await Pair.RunTicksSync(3);

        var duration = TimeSpan.Zero;
        await Server.WaitAssertion(() =>
        {
            var tearComponent = SEntMan.GetComponent<KsBluespaceTearComponent>(tearUid);
            duration = tearComponent.Duration;
            Assert.That(tearComponent.StartTime, Is.EqualTo(spawnTime), "it should be stamped with when it was put in the world");
        });

        var clientUid = Pair.ToClientUid(tearUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Tearing(clientUid), Is.True, "an open tear should have its post-shader on");
            var visualsComponent = CEntMan.GetComponent<KsBluespaceTearVisualsComponent>(clientUid);
            Assert.That(visualsComponent.Progress, Is.InRange(0f, 0.99f), "and be partway through");

            var spriteSystem = CEntMan.System<SpriteSystem>();
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientUid);
            var tearComponent = CEntMan.GetComponent<KsBluespaceTearComponent>(clientUid);
            Assert.That(spriteSystem.LayerMapTryGet((clientUid, spriteComponent), KsBluespaceTearLayers.Canvas, out var canvasIndex, logMissing: false));
            Assert.That(spriteComponent[canvasIndex].Scale, Is.EqualTo(tearComponent.Size), "the canvas should cover the whole tear");
            Assert.That(tearComponent.Size, Is.Not.EqualTo(Vector2.One), "precondition: a size that tells a scaled canvas from an unscaled one");
        });

        await Pair.RunTicksSync(TicksFor(duration));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(clientUid), Is.True, "precondition: the tear entity is still about");
            Assert.That(Tearing(clientUid), Is.False, "the tear should be gone once it has sealed");
            Assert.That(CEntMan.HasComponent<KsBluespaceTearVisualsComponent>(clientUid), Is.False, "and its client half with it");
        });
    }

    [Test]
    public async Task TearDeletedWhileOpenCleansUp()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid tearUid = default;

        await Server.WaitPost(() => tearUid = SEntMan.SpawnAtPosition(_tear, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f)));
        await Pair.RunTicksSync(3);

        var clientUid = Pair.ToClientUid(tearUid);
        await Client.WaitAssertion(() => Assert.That(Tearing(clientUid), Is.True, "precondition: it is open"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(tearUid));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(clientUid), Is.False);
            var query = CEntMan.AllEntityQueryEnumerator<KsBluespaceTearVisualsComponent>();
            Assert.That(query.MoveNext(out _), Is.False, "nothing of the tear should be left on the client");
        });
    }

    /// <summary>
    ///     Content: the decoherence relocation's own effects tear at both ends of the trip.
    /// </summary>
    [Test]
    public async Task DecoherenceRelocationTearsAtBothEnds()
    {
        var origin = await Pair.CreateTestMap();
        var destination = await Pair.CreateTestMap();

        await Server.WaitPost(() =>
        {
            var mobUid = SEntMan.SpawnEntity(MobPrototype, origin.GridCoords);
            Assert.That(Server.System<KsRaidTravelSystem>().TryTravel(mobUid, destination.GridCoords, DecoherenceEffects), Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(TearsOn(origin.MapUid), Is.EqualTo(1), "a tear where it was wrenched out");
            Assert.That(TearsOn(destination.MapUid), Is.EqualTo(1), "and one where it landed");
        });
    }

    private int TearsOn(EntityUid mapUid)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<KsBluespaceTearComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                count++;
        }

        return count;
    }
}
