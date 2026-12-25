#nullable enable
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
        await Pair.RunTicksSync(60);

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

                var cameraEye = new Robust.Shared.Graphics.Eye { Position = viewerEye.Position };
                Assert.That(nightVisionSystem.GetPass(shaderSpace, cameraEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.None),
                    "a camera's view isn't the viewer's");
                Assert.That(nightVisionSystem.GetPass(lightSpace, cameraEye, viewerMap, curTime), Is.EqualTo(PhosphorNightVisionPass.None));
            });
        });
    }
}
