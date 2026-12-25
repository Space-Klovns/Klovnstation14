#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.ZLevel.Physics;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     Every client simulates every fall, but only the one falling predicts its thud: everyone else is sent it.
/// </summary>
public sealed class KsZLevelLandingSoundTest : KsZLevelTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string FallerProto = "KsZLevelTestSoundFaller";
    private const string StepSound = "/Audio/Effects/Footsteps/hull1.ogg";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {FallerProto}
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 100
        mask:
        - Impassable
  - type: InputMover
  - type: MovementSpeedModifier
  - type: MobMover
  - type: Tag
    tags:
    - FootstepSound
  - type: FootstepModifier
    footstepSoundCollection:
      path: {StepSound}
";

    [Test]
    public async Task TestLandingIsHeardOnce([Values] bool ownFall)
    {
        await OverrideTransitCVars();
        var stack = await CreateStack();
        var server = Pair.Server;
        var client = Pair.Client;
        var fallerUid = EntityUid.Invalid;

        await server.WaitPost(() =>
        {
            fallerUid = server.EntMan.SpawnEntity(FallerProto, stack.HoleCoords);
            var viewerUid = ownFall ? fallerUid : server.EntMan.SpawnEntity(null, stack.UnderFloorCoords);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            server.EntMan.System<KsZLevelPhysicsSystem>().TryStartTransit(fallerUid);
        });

        var predicted = new HashSet<EntityUid>();
        var received = new HashSet<EntityUid>();
        var clientFallerUid = EntityUid.Invalid;
        var landedFor = 0;

        // Until a while after the landing, for a second copy to turn up.
        for (var tick = 0; tick < 300 && landedFor < 20; tick++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() => landedFor += server.EntMan.HasComponent<KsZLevelTransitComponent>(fallerUid) ? 0 : 1);
            await client.WaitPost(() =>
            {
                clientFallerUid = client.EntMan.GetEntity(server.EntMan.GetNetEntity(fallerUid));
                var query = client.EntMan.AllEntityQueryEnumerator<AudioComponent, TransformComponent>();
                while (query.MoveNext(out var audioUid, out var audioComponent, out var transformComponent))
                {
                    if (audioComponent.FileName == StepSound && transformComponent.ParentUid == clientFallerUid)
                        (client.EntMan.IsClientSide(audioUid) ? predicted : received).Add(audioUid);
                }
            });
        }

        Assert.That(landedFor, Is.Positive, "the faller never landed, so there was nothing to hear");
        if (!ownFall)
            Assert.That(received, Has.Count.EqualTo(1), "a bystander should be sent the thud once");
        Assert.That(predicted, Has.Count.EqualTo(ownFall ? 1 : 0),
            ownFall ? "whoever falls should hear their own thud at once" : "a bystander heard the thud twice: their own copy and the server's");
    }
}
