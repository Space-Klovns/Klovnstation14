#nullable enable
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Procedural;
using Content.Server.Power.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed partial class KsProcgenNodeScopeTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task HostedDoorProbeUsesNativeInteractionAndMovement(bool bolt)
    {
        MapId sourceMap = default;
        MapId detachedMap = default;
        EntityUid actor = default;
        EntityUid door = default;
        KsProcgenRoomFixtureSystem.HostedDoorProbe? probe = null;
        KsProcgenHostedDoorTraversalObservation? observation = null;
        try
        {
            await AssertOnServer(() =>
            {
                var maps = Server.System<SharedMapSystem>();
                var source = Scene(("Airlock", 2, 1));
                sourceMap = source.Map;
                var original = SEntMan.GetComponent<TransformComponent>(source.Grid);
                var detached = PowerScene();
                detachedMap = detached.Map;
                EntityCoordinates At(float x, float y) => new(detached.Grid, new Vector2(x, y));
                door = SEntMan.SpawnEntity("Airlock", At(2.5f, 1.5f));
                actor = SEntMan.SpawnEntity(KsProcgenRoomFixtureSystem.HostedDoorProbeActor, At(3.5f, 1.5f));
                var supplier = SEntMan.GetComponent<PowerSupplierComponent>(detached.Members[0]);
                supplier.MaxSupply = 100_000;
                supplier.SupplyRampTolerance = supplier.MaxSupply;
                supplier.Enabled = true;
                maps.SetPaused(detachedMap, false);
                Assert.That(maps.TryGetMap(detachedMap, out var root), Is.True);
                var members = SEntMan.GetEntities().Where(uid => uid == root ||
                    SEntMan.TryGetComponent(uid, out TransformComponent? transform) && transform.MapUid == root).ToArray();
                var scene = new KsProcgenHostedPowerScene(detachedMap, root!.Value, detached.Grid, "DoorTrialFixture", members,
                    [], 0, 0, SourceFrame: new(source.Grid, original.MapUid, sourceMap, original.ParentUid,
                        original.LocalPosition, original.LocalRotation, true));
                Assert.That(Server.System<KsProcgenRoomFixtureSystem>().TryPrepareHostedDoorProbe(scene, door, actor,
                    new(3, 1), new(2, 1), new(1, 1), out probe), Is.True);
            });
            await Pair.RunTicksSync(30);
            await AssertOnServer(() =>
            {
                Assert.That(SEntMan.GetComponent<ApcPowerReceiverComponent>(door).Powered, Is.True);
                if (bolt)
                {
                    var bolts = SEntMan.GetComponent<DoorBoltComponent>(door);
                    Assert.That(Server.System<SharedDoorSystem>().TrySetBoltDown((door, bolts), true), Is.True);
                }
            });
            for (var tick = 0; tick <= 300 && observation == null; tick++)
            {
                await AssertOnServer(() => observation = Server.System<KsProcgenRoomFixtureSystem>().SampleHostedDoorProbe(probe!));
                if (observation == null)
                    await Pair.RunTicksSync(1);
            }
            await AssertOnServer(() =>
            {
                Assert.That(observation, Is.Not.Null);
                Assert.That(observation!.IssueCode, Is.EqualTo(bolt ? "HostedDoorProbeOpenRejected" : null), observation.ToString());
                Assert.That(SEntMan.GetComponent<DoorComponent>(door).State, Is.EqualTo(DoorState.Closed));
                var position = SEntMan.GetComponent<TransformComponent>(actor).LocalPosition;
                Assert.That(position.X, Is.EqualTo(bolt ? 3.5f : 1.5f).Within(0.1f));
                Assert.That(Server.System<SharedMapSystem>().IsPaused(sourceMap), Is.True);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                var maps = Server.System<SharedMapSystem>();
                if (maps.TryGetMap(detachedMap, out _))
                    maps.DeleteMap(detachedMap);
                if (maps.TryGetMap(sourceMap, out _))
                    maps.DeleteMap(sourceMap);
            });
        }
    }
}
