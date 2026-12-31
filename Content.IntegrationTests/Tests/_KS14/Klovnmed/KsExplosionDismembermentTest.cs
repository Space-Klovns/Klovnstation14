#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared.Body;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.FixedPoint;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     A single explosion that hurts a body by its <see cref="BodyComponent.DismembermentThreshold"/> takes limbs off it.
/// </summary>
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionDismembermentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // Heat, as piercing damage can take a limb off by itself (DismembermentByDamageSystem).
    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestDismemberExplosion
  damagePerIntensity:
    types:
      Heat: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]

- type: explosion
  id: KsTestDismemberStructuralExplosion
  damagePerIntensity:
    types:
      Heat: 0.1
      Structural: 10
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]

- type: entity
  id: KsTestDismemberCloset
  parent: ClosetBase
  components:
  - type: EntityStorage
    explosionDamageCoefficient: 1

- type: entity
  id: KsTestDismemberSturdyCloset
  parent: KsTestDismemberCloset
  components:
  - type: Destructible
    thresholds: []
";

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsTestDismemberExplosion";
    private readonly ProtoId<ExplosionPrototype> _structuralExplosion = "KsTestDismemberStructuralExplosion";

    [Test]
    public async Task ABigEnoughBlastTakesALimbOff()
    {
        var (victimUid, threshold) = await SpawnVictim();
        var limbs = LimbCount(victimUid);
        await Explode(victimUid, _explosion, threshold + 1f);

        await Server.WaitAssertion(() =>
        {
            AssertHurt(victimUid, threshold);
            Assert.That(LimbCount(victimUid), Is.LessThan(limbs), "a blast over the threshold should take a limb off");
        });
    }

    [Test]
    public async Task ASmallerBlastTakesNone()
    {
        var (victimUid, threshold) = await SpawnVictim();
        var limbs = LimbCount(victimUid);
        await Explode(victimUid, _explosion, threshold * 0.9f);

        await Server.WaitAssertion(() =>
        {
            AssertHurt(victimUid, threshold * 0.8f);
            Assert.That(LimbCount(victimUid), Is.EqualTo(limbs), "a blast under the threshold should take nothing off");
        });
    }

    /// <summary>
    ///     Any arm, hand, leg or foot is as likely as the others to come off, however far away the blast was, and never the
    ///         head.
    /// </summary>
    [Test]
    public async Task AnyLimbButTheHeadIsAsLikely([Values(0f, 8f)] float distance)
    {
        // Enough to tell a skewed choice from chance.
        const int victims = 800;

        var (firstUid, threshold) = await SpawnVictim();
        var victimUids = new List<EntityUid> { firstUid };
        var intensity = threshold * 1.2f;
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(firstUid).Coordinates;
            while (victimUids.Count < victims)
                victimUids.Add(SEntMan.SpawnEntity(Human, coordinates));

            // Strong enough at the victims, wherever it is set off.
            var epicenter = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(firstUid).Offset(new Vector2(distance, 0f));
            SEntMan.System<ExplosionSystem>().QueueExplosion(epicenter, _explosion, totalIntensity: intensity * 500f, slope: intensity, maxTileIntensity: intensity, cause: null);
        });
        await Server.WaitRunTicks(30);

        await Server.WaitAssertion(() =>
        {
            AssertHurt(firstUid, threshold);
            Assert.That(victimUids.All(uid => Limbs(uid).Any(limbUid => SEntMan.GetComponent<OrganComponent>(limbUid).Category == Head)), "nobody should lose their head");

            // What came off by itself, and not with the limb it is on.
            var lost = new Dictionary<ProtoId<OrganCategoryPrototype>, int>();
            var organEnumerator = SEntMan.AllEntityQueryEnumerator<OrganComponent, TransformComponent>();
            while (organEnumerator.MoveNext(out var organComponent, out var transformComponent))
            {
                if (organComponent.HierarchyUid == null && organComponent.Category is { } category && !SEntMan.HasComponent<OrganComponent>(transformComponent.ParentUid))
                    lost[category] = lost.GetValueOrDefault(category) + 1;
            }

            var spread = string.Join(", ", lost);
            Assert.That(lost, Has.Count.EqualTo(8), $"two arms, hands, legs and feet should each come off: {spread}");

            // Chi-squared with seven degrees of freedom: an even choice goes over this about once in a million runs.
            var mean = lost.Values.Sum() / 8f;
            Assert.That(lost.Values.Sum(count => (count - mean) * (count - mean) / mean), Is.LessThan(40f), $"some limbs are likelier than others: {spread}");
        });
    }

    /// <summary>
    ///     A limb flies off no faster than a loose item would, not at the raw force of the blast.
    /// </summary>
    [Test]
    public async Task ALimbFliesLikeAnyItem()
    {
        var (victimUid, threshold) = await SpawnVictim();
        EntityUid[] limbUids = [];
        await Server.WaitPost(() => limbUids = Limbs(victimUid));
        await Explode(victimUid, _explosion, threshold + 1f, offset: 0.2f);

        await Server.WaitAssertion(() =>
        {
            var speeds = limbUids.Except(Limbs(victimUid)).Select(uid => SEntMan.GetComponent<PhysicsComponent>(uid).LinearVelocity.Length()).ToArray();
            // Thrown once as it comes off and once as something lying in the blast.
            Assert.That(speeds.Max(), Is.InRange(1f, 2f * ExplosionSystem.KsMaxItemThrowSpeed));
        });
    }

    /// <summary>
    ///     A breaching charge is no worse for people than what it does to them, however much it does to walls.
    /// </summary>
    [Test]
    public async Task DamageABodyDoesntTakeDoesntCount()
    {
        var (victimUid, threshold) = await SpawnVictim();
        var limbs = LimbCount(victimUid);
        await Explode(victimUid, _structuralExplosion, threshold);

        await Server.WaitAssertion(() =>
        {
            AssertHurt(victimUid, threshold * 0.05f);
            Assert.That(LimbCount(victimUid), Is.EqualTo(limbs), "structural damage should not take limbs off");
        });
    }

    /// <summary>
    ///     Someone in a closet can lose a limb too. It stays in there with them, or comes out with them if the closet
    ///         doesn't survive.
    /// </summary>
    [Test]
    public async Task ABodyInAClosetLosesOne([Values("KsTestDismemberCloset", "KsTestDismemberSturdyCloset")] string closetId)
    {
        var (victimUid, threshold) = await SpawnVictim();
        var limbs = LimbCount(victimUid);
        EntityUid closetUid = default;
        EntityUid[] limbUids = [];
        await Server.WaitAssertion(() =>
        {
            closetUid = SEntMan.SpawnEntity(closetId, SEntMan.GetComponent<TransformComponent>(victimUid).Coordinates);
            Assert.That(SEntMan.System<SharedEntityStorageSystem>().Insert(victimUid, closetUid), "precondition: the victim is in the closet");
            limbUids = Limbs(victimUid);
        });
        await Explode(closetUid, _explosion, threshold + 1f);

        await Server.WaitAssertion(() =>
        {
            AssertHurt(victimUid, threshold);
            Assert.That(LimbCount(victimUid), Is.LessThan(limbs), "it should lose a limb as in the open");

            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var closetSurvived = SEntMan.EntityExists(closetUid);
            Assert.That(closetSurvived, Is.EqualTo(closetId == "KsTestDismemberSturdyCloset"), "precondition: only the sturdy closet survives");
            foreach (var limbUid in limbUids.Except(Limbs(victimUid)))
            {
                Assert.That(SEntMan.EntityExists(limbUid), "the limb should not be lost");
                if (closetSurvived && !limbUids.Contains(SEntMan.GetComponent<TransformComponent>(limbUid).ParentUid)) // a foot is on its leg
                    Assert.That(containerSystem.TryGetContainingContainer(limbUid, out var container) && container.Owner == closetUid, $"{SEntMan.ToPrettyString(limbUid)} should be in the closet");
            }
        });
    }

    /// <summary>
    ///     Where there is only room for the body, as in a mech, the limb falls out.
    /// </summary>
    [Test]
    public async Task ALimbWithNoRoomFallsOut()
    {
        var (victimUid, _) = await SpawnVictim();
        await Server.WaitAssertion(() =>
        {
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var gridUid = SEntMan.GetComponent<TransformComponent>(victimUid).ParentUid;
            var holderUid = SEntMan.SpawnEntity(null, SEntMan.GetComponent<TransformComponent>(victimUid).Coordinates);
            Assert.That(containerSystem.Insert(victimUid, containerSystem.EnsureContainer<ContainerSlot>(holderUid, "slot")), "precondition: the body is in the slot");

            var limbUid = Limbs(victimUid).First();
            SEntMan.System<DismembermentSystem>().DismemberPart(victimUid, limbUid);
            Assert.That(SEntMan.GetComponent<TransformComponent>(limbUid).ParentUid, Is.EqualTo(gridUid));
        });
    }

    private async Task<(EntityUid Uid, float Threshold)> SpawnVictim()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(Human, testMap.GridCoords));
        return (uid, (float)SEntMan.GetComponent<BodyComponent>(uid).DismembermentThreshold);
    }

    /// <summary>
    ///     Sets off an explosion of <paramref name="intensity"/> where the entity is, and lets it finish.
    /// </summary>
    private async Task Explode(EntityUid uid, ProtoId<ExplosionPrototype> explosion, float intensity, float offset = 0f)
    {
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(uid).Offset(new Vector2(offset, 0f));
            SEntMan.System<ExplosionSystem>().QueueExplosion(coordinates, explosion, totalIntensity: intensity, slope: intensity, maxTileIntensity: intensity, cause: null);
        });
        await Server.WaitRunTicks(10);
    }

    private void AssertHurt(EntityUid uid, float atLeast)
    {
        Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(uid), Is.GreaterThanOrEqualTo(FixedPoint2.New(atLeast)), "precondition: the blast hurt it");
    }

    private EntityUid[] Limbs(EntityUid uid)
    {
        return SEntMan.GetComponent<BodyComponent>(uid).PresentOrganCategories
            .Where(pair => OrganSearchSystem.GetPartType(pair.Key) is not (BodyPartType.Other or BodyPartType.Torso))
            .Select(pair => pair.Value.Owner)
            .ToArray();
    }

    private int LimbCount(EntityUid uid)
    {
        return Limbs(uid).Length;
    }
}
