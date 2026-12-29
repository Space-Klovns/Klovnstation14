#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     A targeted shot can still be flying after what it was aimed at is deleted. Sending its state then must not
///         log an error for every player who is sent it.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedGunSystem))]
public sealed class KsTargetedProjectileStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _shotPrototype = "KsTestTargetedShot";
    private readonly EntProtoId _targetPrototype = "KsTestShotTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTargetedShot
  components:
  - type: TargetedProjectile

- type: entity
  id: KsTestShotTarget
";

    [Test]
    public async Task DeletedTargetIsSentQuietly()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid shotUid = default;
        EntityUid targetUid = default;

        await Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, SEntMan.SpawnAtPosition(_targetPrototype, coordinates));
            targetUid = SEntMan.SpawnAtPosition(_targetPrototype, coordinates);
            shotUid = SEntMan.SpawnAtPosition(_shotPrototype, coordinates);
            SetTarget(shotUid, targetUid);
        });

        await Pair.RunTicksSync(10);
        var clientShotUid = Pair.ToClientUid(shotUid);
        var clientTargetUid = Pair.ToClientUid(targetUid);

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<TargetedProjectileComponent>(clientShotUid).Target, Is.EqualTo(clientTargetUid),
                "a living target did not reach the client"));

        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(targetUid);
            SEntMan.Dirty(shotUid, SEntMan.GetComponent<TargetedProjectileComponent>(shotUid));
        });

        // An error logged while the state is sent fails the test by itself.
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<TargetedProjectileComponent>(clientShotUid).Target, Is.EqualTo(EntityUid.Invalid),
                "the client kept a deleted target"));
    }

    private void SetTarget(EntityUid shotUid, EntityUid targetUid)
    {
        var component = SEntMan.GetComponent<TargetedProjectileComponent>(shotUid);
#pragma warning disable RA0002 // Only a fired gun sets this; the state is what is under test.
        component.Target = targetUid;
#pragma warning restore RA0002
        SEntMan.Dirty(shotUid, component);
    }
}
