#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.AimedApart;
using Content.Shared._KS14.Weapons.Hitscan;
using Content.Shared.Standing;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
/// Which of a rider and its mount a ray through both of them can hit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAimedApartFromMountSystem))]
public sealed class KsAimedApartFromMountTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestAimedApartMount
  components:
  - type: MobState
  - type: StandingState

- type: entity
  id: KsTestAimedApartRider
  components:
  - type: KsAimedApartFromMount

- type: entity
  id: KsTestAimedApartPlainRider
";

    public enum Aim
    {
        Nothing,
        Rider,
        Mount,
    }

    [Test]
    [TestCase(Aim.Nothing, false, false, true)]
    [TestCase(Aim.Mount, false, false, true)]
    [TestCase(Aim.Rider, false, true, false)]
    // A mount that is down hides nothing.
    [TestCase(Aim.Nothing, true, true, true)]
    [TestCase(Aim.Rider, true, true, false)]
    public async Task RayPassesTheOneItIsNotMeantFor(Aim aim, bool mountDown, bool hitsRider, bool hitsMount)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mount = SEntMan.SpawnEntity("KsTestAimedApartMount", map.GridCoords);
            var rider = SEntMan.SpawnEntity("KsTestAimedApartRider", new EntityCoordinates(mount, Vector2.Zero));
            if (mountDown)
                Assert.That(SEntMan.System<StandingStateSystem>().Down(mount, playSound: false, dropHeldItems: false, force: true), Is.True);

            var hits = Cast(aim switch { Aim.Rider => rider, Aim.Mount => mount, _ => null }, rider, mount);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(hits.Contains(rider), Is.EqualTo(hitsRider), "Wrong answer for the rider.");
                Assert.That(hits.Contains(mount), Is.EqualTo(hitsMount), "Wrong answer for the mount.");
            }
        });
    }

    [Test]
    public async Task OthersAreHitAsUsual()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mount = SEntMan.SpawnEntity("KsTestAimedApartMount", map.GridCoords);
            var plainRider = SEntMan.SpawnEntity("KsTestAimedApartPlainRider", new EntityCoordinates(mount, Vector2.Zero));
            // On the floor, not on a mob.
            var loose = SEntMan.SpawnEntity("KsTestAimedApartRider", map.GridCoords);

            Assert.That(Cast(null, plainRider, mount, loose), Is.EquivalentTo(new[] { plainRider, mount, loose }));
            Assert.That(Cast(plainRider, plainRider, mount, loose), Is.EquivalentTo(new[] { plainRider, mount, loose }));
        });
    }

    private HashSet<EntityUid> Cast(EntityUid? target, params EntityUid[] crossed)
    {
        var results = new List<RayCastResults>();
        foreach (var uid in crossed)
            results.Add(new RayCastResults(1f, Vector2.Zero, uid));

        var ev = new KsModifyHitscanTargetsEvent(EntityUid.Invalid, target, results);
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);

        var hits = new HashSet<EntityUid>();
        foreach (var result in results)
            hits.Add(result.HitEntity);
        return hits;
    }
}
