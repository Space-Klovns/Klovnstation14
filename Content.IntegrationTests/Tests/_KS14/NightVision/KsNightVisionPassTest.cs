#nullable enable
#pragma warning disable RA0002 // the test sets component state by hand
using Content.Client._KS14.NightVision;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.NightVision;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.NightVision;

/// <summary>
///     Which render passes get night vision, and what of it. The source is on the viewer itself here, not worn, which
///         never got the image: that took a component only goggles give.
/// </summary>
[TestFixture]
[TestOf(typeof(PhosphorNightVisionSystem))]
public sealed class KsNightVisionPassTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private readonly EntProtoId _cartridgePrototype = "KsTestNightVisionGlowCartridge";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestNightVisionGlowCartridge
  components:
  - type: PhosphorNightVisionGlow
    duration: 5
";

    [Test]
    public async Task TheImageIsForTheViewersOwnEyeAndMap()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var viewerUid = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            SEntMan.AddComponent<PhosphorNightVisionComponent>(viewerUid);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(viewerUid, true);
        });

        // Until it has been put on. The assertion below says so if it never is.
        var phase = PhosphorNightVisionPhase.Off;
        for (var ticks = 0; ticks < 1200 && phase != PhosphorNightVisionPhase.On; ticks += 10)
        {
            await Pair.RunTicksSync(10);
            await Client.WaitPost(() => phase = Client.System<PhosphorNightVisionSystem>().Phase);
        }

        await Client.WaitAssertion(() =>
        {
            var nightVisionSystem = Client.System<PhosphorNightVisionSystem>();
            var viewerUid = Client.Session!.AttachedEntity!.Value;
            Assert.That(nightVisionSystem.Phase, Is.EqualTo(PhosphorNightVisionPhase.On), "precondition: night vision is on");
            Assert.That(CEntMan.HasComponent<PhosphorNightVisionRecipientComponent>(viewerUid), Is.False, "precondition: nothing is worn");

            var curTime = Client.Resolve<IGameTiming>().CurTime;
            var viewerEye = CEntMan.GetComponent<EyeComponent>(viewerUid).Eye;
            var viewerMap = viewerEye.Position.MapId;
            Assert.That(viewerMap, Is.EqualTo(testMap.MapId), "precondition: the eye is on the viewer's map");
            var levelBelow = new MapId((int)viewerMap + 1000);

            var lightSpace = PhosphorNightVisionOverlay.LightSpace;
            var shaderSpace = PhosphorNightVisionOverlay.ShaderSpace;
            Assert.Multiple(() =>
            {
                Assert.That(nightVisionSystem.GetPass(shaderSpace, viewerEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.Image),
                    "a source on the viewer itself gives the image");
                Assert.That(nightVisionSystem.GetPass(lightSpace, viewerEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.Light));

                Assert.That(nightVisionSystem.GetPass(shaderSpace, viewerEye, levelBelow, curTime), Is.EqualTo(PhosphorNightVisionPass.None),
                    "a level below goes through the image once, with the viewer's own level over it");
                Assert.That(nightVisionSystem.GetPass(lightSpace, viewerEye, levelBelow, curTime), Is.EqualTo(PhosphorNightVisionPass.Light),
                    "a level below still gets the added light");
                Assert.That(nightVisionSystem.GetPass(shaderSpace, viewerEye, levelBelow, curTime, overheadGap: true), Is.EqualTo(PhosphorNightVisionPass.Image),
                    "a lift overhead is drawn over the finished image, so it needs its own");

                var cameraEye = new Robust.Shared.Graphics.Eye { Position = viewerEye.Position };
                Assert.That(nightVisionSystem.GetPass(shaderSpace, cameraEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.None),
                    "a camera's view isn't the viewer's");
                Assert.That(nightVisionSystem.GetPass(lightSpace, cameraEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.None));
            });
        });
    }

    /// <summary>
    ///     A glow starts when it is told to, not when the entity is spawned or first seen, which made every old casing
    ///         glow as if just fired.
    /// </summary>
    [Test]
    public async Task AGlowStartsOnlyWhenToldTo()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid freshUid = default, spentUid = default;
        var startTime = System.TimeSpan.Zero;

        await Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, SEntMan.SpawnAtPosition(HumanPrototype, coordinates));
            freshUid = SEntMan.SpawnAtPosition(_cartridgePrototype, coordinates);
            spentUid = SEntMan.SpawnAtPosition(_cartridgePrototype, coordinates);

            startTime = Server.Resolve<IGameTiming>().CurTime - System.TimeSpan.FromSeconds(1);
            var spentComponent = SEntMan.GetComponent<PhosphorNightVisionGlowComponent>(spentUid);
            spentComponent.StartTime = startTime;
            SEntMan.Dirty(spentUid, spentComponent);
        });
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PhosphorNightVisionGlowComponent>(freshUid).StartTime, Is.Null, "spawned, on the server"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<PhosphorNightVisionGlowComponent>(Pair.ToClientUid(freshUid)).StartTime, Is.Null, "spawned, on the client");
            Assert.That(CEntMan.GetComponent<PhosphorNightVisionGlowComponent>(Pair.ToClientUid(spentUid)).StartTime, Is.EqualTo(startTime),
                "seen for the first time after it was spent");
        });
    }
}
