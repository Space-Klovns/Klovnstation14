#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.WallHealer;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Emag.Components;
using Content.Shared.Emag.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stacks;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.WallHealer;

[TestFixture]
[TestOf(typeof(KsWallHealerSystem))]
public sealed class KsWallHealerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestWallHealer
  components:
  - type: Transform
    anchored: true
  - type: ContainerContainer
    containers:
      supplies: !type:Container
  - type: KsWallHealer
    pools:
    - !type:KsWallHealerDamagePool
      capacity: 20
      damageTypes:
      - Piercing
      - Slash
    - !type:KsWallHealerBloodPool
      capacity: 20
      targetBloodLevel: 0.9
    treatmentFraction: 0.25
    treatmentInterval: 0.5
    selfInsertDelay: 0.1
    rechargeRate: 0.1
    allowance: null

- type: entity
  parent: KsTestWallHealer
  id: KsTestWallHealerRequiresId
  components:
  - type: KsWallHealer
    requiresIdCard: true

- type: entity
  parent: KsTestWallHealer
  id: KsTestWallHealerForNobody
  components:
  - type: KsWallHealer
    treatableDamageContainers: []

- type: ksWallHealerAllowance
  id: KsTestWallHealerAllowance
  name: ks-wall-healer-allowance-standard
  limit: 3
  recoveryTime: 30

- type: ksWallHealerAllowance
  id: KsTestWallHealerOtherAllowance
  name: ks-wall-healer-allowance-standard
  limit: 3
  recoveryTime: 30

- type: entity
  parent: KsTestWallHealer
  id: KsTestWallHealerLimited
  components:
  - type: KsWallHealer
    allowance: KsTestWallHealerAllowance

- type: entity
  parent: KsTestWallHealer
  id: KsTestWallHealerOtherLimited
  components:
  - type: KsWallHealer
    allowance: KsTestWallHealerOtherAllowance
";

    private readonly EntProtoId _healerProto = "KsTestWallHealer";
    private readonly EntProtoId _requiresIdHealerProto = "KsTestWallHealerRequiresId";
    private readonly EntProtoId _nobodyHealerProto = "KsTestWallHealerForNobody";
    private readonly EntProtoId _limitedHealerProto = "KsTestWallHealerLimited";
    private readonly EntProtoId _otherLimitedHealerProto = "KsTestWallHealerOtherLimited";
    private readonly ProtoId<KsWallHealerAllowancePrototype> _testAllowance = "KsTestWallHealerAllowance";
    private static readonly EntProtoId HumanProto = "MobHuman";
    private static readonly EntProtoId IdCardProto = "PassengerIDCard";
    private static readonly EntProtoId GauzeProto = "Gauze";
    private static readonly EntProtoId StandardHealerProto = "KsWallHealer";
    private static readonly EntProtoId EmergencyHealerProto = "KsWallHealerEmergency";
    private static readonly ProtoId<DamageTypePrototype> Piercing = "Piercing";
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";

    private int SecondsToTicks(float seconds)
    {
        return (int)MathF.Ceiling(seconds * (float)Pair.Server.ResolveDependency<IGameTiming>().TickRate) + 1;
    }

    private Entity<KsWallHealerComponent> Healer(EntityUid uid)
    {
        return (uid, Pair.Server.EntMan.GetComponent<KsWallHealerComponent>(uid));
    }

    private float PoolAmount(EntityUid healerUid, int poolIndex)
    {
        return Pair.Server.EntMan.System<KsWallHealerSystem>().GetPoolAmount(Healer(healerUid), poolIndex);
    }

    private DamageSpecifier Damage(EntityUid uid)
    {
        var entityManager = Pair.Server.EntMan;
        return entityManager.System<DamageableSystem>().GetPositiveDamage((uid, entityManager.GetComponent<DamageableComponent>(uid)));
    }

    private static FixedPoint2 DamageOf(DamageSpecifier damage, ProtoId<DamageTypePrototype> type)
    {
        return damage.DamageDict.TryGetValue(type, out var value) ? value : FixedPoint2.Zero;
    }

    /// <summary>
    ///     The patient's blood, in units. The bloodstream's own level is rounded to hundredths, coarser than a treatment.
    /// </summary>
    private float BloodVolume(EntityUid patientUid)
    {
        var entityManager = Pair.Server.EntMan;
        var bloodstreamComponent = entityManager.GetComponent<BloodstreamComponent>(patientUid);
        Assert.That(entityManager.System<SharedSolutionContainerSystem>()
            .TryGetSolution(patientUid, bloodstreamComponent.BloodSolutionName, out _, out var bloodSolution), Is.True);

        var volume = float.MaxValue;
        foreach (var (reagentId, _) in bloodstreamComponent.BloodReferenceSolution.Contents)
            volume = MathF.Min(volume, (float)bloodSolution!.GetTotalPrototypeQuantity(reagentId.Prototype));

        return volume;
    }

    private float NormalBloodVolume(EntityUid patientUid)
    {
        return (float)Pair.Server.EntMan.GetComponent<BloodstreamComponent>(patientUid).BloodReferenceSolution.Volume;
    }

    /// <summary>
    ///     A healer and a patient beside it, the patient damaged.
    /// </summary>
    private async Task<(EntityUid Healer, EntityUid Patient)> SpawnHealerAndPatient(EntProtoId healerProto, DamageSpecifier damage)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid healerUid = default;
        EntityUid patientUid = default;

        await server.WaitPost(() =>
        {
            healerUid = server.EntMan.SpawnAtPosition(healerProto, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));
            patientUid = server.EntMan.SpawnAtPosition(HumanProto, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            server.EntMan.System<DamageableSystem>().ChangeDamage(patientUid, damage, ignoreResistances: true);
        });

        await Pair.RunTicksSync(1);
        return (healerUid, patientUid);
    }

    private Task InsertOwnHand(EntityUid healerUid, EntityUid patientUid)
    {
        return InsertHand(healerUid, patientUid, patientUid);
    }

    private async Task InsertHand(EntityUid healerUid, EntityUid userUid, EntityUid patientUid)
    {
        var server = Pair.Server;
        var insertDelay = TimeSpan.Zero;
        await server.WaitPost(() =>
        {
            var healer = Healer(healerUid);
            insertDelay = userUid == patientUid ? healer.Comp.SelfInsertDelay : healer.Comp.OtherInsertDelay;
            Assert.That(server.EntMan.System<KsWallHealerSystem>().TryStartInsert(healer, userUid, patientUid), Is.True);
        });

        // Until it goes in, with the insert delay as no more than a lower bound.
        var maxTicks = SecondsToTicks((float)insertDelay.TotalSeconds + 5f);
        var ticks = 0;
        var inserted = false;
        for (; ticks < maxTicks && !inserted; ticks++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() => inserted = Healer(healerUid).Comp.Patient == patientUid);
        }

        await server.WaitAssertion(() =>
            Assert.That(Healer(healerUid).Comp.Patient, Is.EqualTo(patientUid), "the patient's hand never went in"));
    }

    private async Task WaitOneTreatment(EntityUid healerUid)
    {
        await Pair.RunTicksSync(SecondsToTicks((float)Healer(healerUid).Comp.TreatmentInterval.TotalSeconds));
    }

    /// <summary>
    ///     Each treatment takes a share of each pool's capacity, split across the pool's damage types by how much of each
    ///         the patient has, leaves damage outside the pool alone, and restores blood.
    /// </summary>
    [Test]
    public async Task TreatmentHealsAcrossPoolTypesAndDrainsThePools()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 10, [Slash] = 30, [Heat] = 10 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_healerProto, damage);
        var bloodstreamSystem = server.EntMan.System<SharedBloodstreamSystem>();

        var bloodBefore = 0f;
        await server.WaitPost(() =>
        {
            bloodstreamSystem.TryModifyBloodLevel(patientUid, -150);
            bloodBefore = BloodVolume(patientUid);
        });

        await InsertOwnHand(healerUid, patientUid);

        await server.WaitAssertion(() =>
        {
            // A new patient is treated straight away.
            var healer = Healer(healerUid);
            var perTreatment = healer.Comp.Pools[0].Capacity * healer.Comp.TreatmentFraction;
            var after = Damage(patientUid);

            Assert.That((float)(DamageOf(after, Piercing) + DamageOf(after, Slash)), Is.EqualTo(40f - perTreatment).Within(0.02f));
            Assert.That((float)DamageOf(after, Piercing), Is.EqualTo(10f - perTreatment * 0.25f).Within(0.02f), "split by the share of each type");
            Assert.That(DamageOf(after, Heat), Is.GreaterThanOrEqualTo(FixedPoint2.New(10)), "heat was healed, though it isn't in the pool");
            Assert.That(PoolAmount(healerUid, 0), Is.EqualTo(healer.Comp.Pools[0].Capacity - perTreatment).Within(0.02f));

            var perBloodTreatment = healer.Comp.Pools[1].Capacity * healer.Comp.TreatmentFraction;
            Assert.That(BloodVolume(patientUid) - bloodBefore, Is.GreaterThanOrEqualTo(perBloodTreatment - 0.05f), "a treatment's worth of blood wasn't restored");
            Assert.That(PoolAmount(healerUid, 1), Is.EqualTo(healer.Comp.Pools[1].Capacity - perBloodTreatment).Within(0.05f), "the blood pool wasn't drawn on");
        });

        await WaitOneTreatment(healerUid);

        await server.WaitAssertion(() =>
        {
            var healer = Healer(healerUid);
            var perTreatment = healer.Comp.Pools[0].Capacity * healer.Comp.TreatmentFraction;
            var after = Damage(patientUid);
            Assert.That((float)(DamageOf(after, Piercing) + DamageOf(after, Slash)), Is.EqualTo(40f - 2 * perTreatment).Within(0.04f), "the second treatment did not happen an interval later");
        });
    }

    /// <summary>
    ///     An emagged healer hurts whoever puts their hand in, and draws on no pool to do it.
    /// </summary>
    [Test]
    public async Task EmaggedHealerHurtsInsteadOfTreating()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 10 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_healerProto, damage);

        await server.WaitPost(() =>
        {
            server.EntMan.EnsureComponent<EmaggedComponent>(healerUid).EmagType |= EmagType.Interaction;
        });

        await InsertOwnHand(healerUid, patientUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(DamageOf(Damage(patientUid), Piercing), Is.GreaterThan(FixedPoint2.New(10)), "the emagged healer did no harm");
            Assert.That(PoolAmount(healerUid, 0), Is.EqualTo(Healer(healerUid).Comp.Pools[0].Capacity), "it drew on a pool");
        });
    }

    /// <summary>
    ///     A healer whose container kinds don't take the patient's leaves them, and its pools, as they are.
    /// </summary>
    [Test]
    public async Task PatientOfAnUntreatableKindIsLeftAlone()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 10 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_nobodyHealerProto, damage);

        await InsertOwnHand(healerUid, patientUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(DamageOf(Damage(patientUid), Piercing), Is.GreaterThanOrEqualTo(FixedPoint2.New(10)));
            Assert.That(PoolAmount(healerUid, 0), Is.EqualTo(Healer(healerUid).Comp.Pools[0].Capacity));
        });
    }

    /// <summary>
    ///     Blood only comes back up to the pool's target level, however full the pool is.
    /// </summary>
    [Test]
    public async Task BloodIsOnlyRestoredUpToTheTarget()
    {
        var server = Pair.Server;
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_healerProto, new DamageSpecifier());
        var bloodstreamSystem = server.EntMan.System<SharedBloodstreamSystem>();

        var targetVolume = 0f;
        var shortBy = 0f;
        await server.WaitPost(() =>
        {
            var healer = Healer(healerUid);
            targetVolume = ((KsWallHealerBloodPool)healer.Comp.Pools[1]).TargetBloodLevel * NormalBloodVolume(patientUid);
            // Under the target by less than one treatment gives, so a treatment that ignored the target would overshoot.
            shortBy = healer.Comp.Pools[1].Capacity * healer.Comp.TreatmentFraction / 2f;
            bloodstreamSystem.TryModifyBloodLevel(patientUid, FixedPoint2.New(targetVolume - shortBy - BloodVolume(patientUid)));
        });

        await InsertOwnHand(healerUid, patientUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(BloodVolume(patientUid), Is.GreaterThanOrEqualTo(targetVolume - 0.05f), "blood wasn't brought to the target");
            var healer = Healer(healerUid);
            Assert.That(PoolAmount(healerUid, 1), Is.EqualTo(healer.Comp.Pools[1].Capacity - shortBy).Within(0.05f), "the pool paid for more blood than it gave");
        });
    }

    /// <summary>
    ///     Someone else can put a downed patient's hand in, and the patient is treated though they can't act.
    /// </summary>
    [Test]
    public async Task AMedicCanPutADownedPatientsHandIn()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 150 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_healerProto, damage);

        EntityUid medicUid = default;
        await server.WaitPost(() =>
        {
            Assert.That(server.EntMan.System<MobStateSystem>().IsCritical(patientUid), Is.True, "the test needs a downed patient");
            medicUid = server.EntMan.SpawnAtPosition(HumanProto, new EntityCoordinates(server.EntMan.GetComponent<TransformComponent>(patientUid).Coordinates.EntityId, 0.5f, 1.5f));
        });

        await InsertHand(healerUid, medicUid, patientUid);

        await server.WaitAssertion(() =>
            Assert.That(DamageOf(Damage(patientUid), Piercing), Is.LessThan(FixedPoint2.New(150)), "the downed patient wasn't treated"));
    }

    /// <summary>
    ///     A station that requires an ID card does nothing for a patient without one, and treats them once they have one.
    /// </summary>
    [Test]
    public async Task RequiresIdCardRefusesPatientsWithoutOne()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 20 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_requiresIdHealerProto, damage);

        await InsertOwnHand(healerUid, patientUid);
        await WaitOneTreatment(healerUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(DamageOf(Damage(patientUid), Piercing), Is.EqualTo(FixedPoint2.New(20)), "treated without an ID card");
            Assert.That(PoolAmount(healerUid, 0), Is.EqualTo(Healer(healerUid).Comp.Pools[0].Capacity));
        });

        await server.WaitPost(() =>
        {
            var cardUid = server.EntMan.SpawnAtPosition(IdCardProto, server.EntMan.GetComponent<TransformComponent>(patientUid).Coordinates);
            Assert.That(server.EntMan.System<InventorySystem>().TryEquip(patientUid, cardUid, "id", silent: true, force: true), Is.True);
        });

        await WaitOneTreatment(healerUid);

        await server.WaitAssertion(() =>
            Assert.That(DamageOf(Damage(patientUid), Piercing), Is.LessThan(FixedPoint2.New(20)), "not treated with an ID card"));
    }

    /// <summary>
    ///     A patient with a passenger ID card, beside a station drawing on the test allowance.
    /// </summary>
    private async Task<(EntityUid Healer, EntityUid Patient)> SpawnLimitedHealerAndCardHolder(DamageSpecifier damage)
    {
        var server = Pair.Server;
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_limitedHealerProto, damage);

        await server.WaitPost(() =>
        {
            var cardUid = server.EntMan.SpawnAtPosition(IdCardProto, server.EntMan.GetComponent<TransformComponent>(patientUid).Coordinates);
            Assert.That(server.EntMan.System<InventorySystem>().TryEquip(patientUid, cardUid, "id", silent: true, force: true), Is.True);

            var perTreatment = Healer(healerUid).Comp.Pools[0].Capacity * Healer(healerUid).Comp.TreatmentFraction;
            Assert.That(perTreatment, Is.GreaterThan(TestAllowance.Limit), "the test needs a treatment bigger than the allowance");
        });

        return (healerUid, patientUid);
    }

    private KsWallHealerAllowancePrototype TestAllowance => Pair.Server.ProtoMan.Index(_testAllowance);

    /// <summary>
    ///     Another station beside <paramref name="healerUid"/>.
    /// </summary>
    private async Task<EntityUid> SpawnSecondHealer(EntProtoId healerProto, EntityUid healerUid)
    {
        var server = Pair.Server;
        EntityUid otherHealerUid = default;
        await server.WaitPost(() =>
        {
            var gridUid = server.EntMan.GetComponent<TransformComponent>(healerUid).Coordinates.EntityId;
            otherHealerUid = server.EntMan.SpawnAtPosition(healerProto, new EntityCoordinates(gridUid, 0.5f, 1.5f));
        });

        return otherHealerUid;
    }

    // Over these tests' few seconds an allowance recovering over the test allowance's long recovery time barely moves.
    private const float RecoveryTolerance = 0.25f;

    /// <summary>
    ///     The ID card's allowance caps treatment from every station drawing on it, and recovers with time. A station
    ///         drawing on a different one treats a patient who has used it up.
    /// </summary>
    [Test]
    public async Task IdAllowanceLimitsTreatmentAcrossItsStationsAndRecovers()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 30 } };
        var (healerUid, patientUid) = await SpawnLimitedHealerAndCardHolder(damage);
        var otherHealerUid = await SpawnSecondHealer(_limitedHealerProto, healerUid);
        var limit = TestAllowance.Limit;

        await InsertOwnHand(healerUid, patientUid);

        await server.WaitAssertion(() =>
            Assert.That((float)DamageOf(Damage(patientUid), Piercing), Is.EqualTo(30f - limit).Within(RecoveryTolerance), "the allowance didn't cap the treatment"));

        await WaitOneTreatment(healerUid);

        await server.WaitAssertion(() =>
            Assert.That((float)DamageOf(Damage(patientUid), Piercing), Is.EqualTo(30f - limit).Within(RecoveryTolerance), "treated past a spent allowance"));

        // Another station draws on the same allowance.
        await server.WaitPost(() => server.EntMan.System<KsWallHealerSystem>().StopTreatment(Healer(healerUid)));
        await InsertOwnHand(otherHealerUid, patientUid);

        var spentDamage = FixedPoint2.Zero;
        await server.WaitAssertion(() =>
        {
            spentDamage = DamageOf(Damage(patientUid), Piercing);
            Assert.That((float)spentDamage, Is.EqualTo(30f - limit).Within(RecoveryTolerance), "another station ignored the spent allowance");
        });

        // A third station draws on a different one.
        await server.WaitPost(() => server.EntMan.System<KsWallHealerSystem>().StopTreatment(Healer(otherHealerUid)));
        var differentHealerUid = await SpawnSecondHealer(_otherLimitedHealerProto, healerUid);
        await InsertOwnHand(differentHealerUid, patientUid);

        await server.WaitAssertion(() =>
            Assert.That((float)DamageOf(Damage(patientUid), Piercing), Is.EqualTo(30f - 2 * limit).Within(RecoveryTolerance), "the other allowance was spent too"));

        // Back to one on the spent allowance.
        await server.WaitPost(() => server.EntMan.System<KsWallHealerSystem>().StopTreatment(Healer(differentHealerUid)));
        await InsertOwnHand(otherHealerUid, patientUid);
        await server.WaitPost(() => spentDamage = DamageOf(Damage(patientUid), Piercing));

        // A tenth of the recovery time brings back a tenth of the limit.
        await Pair.RunTicksSync(SecondsToTicks((float)TestAllowance.RecoveryTime.TotalSeconds / 10f));

        await server.WaitAssertion(() =>
            Assert.That((float)DamageOf(Damage(patientUid), Piercing), Is.LessThan((float)spentDamage - limit / 20f), "the allowance never recovered"));
    }

    /// <summary>
    ///     Walking off takes the hand out, and with nobody using it the station recharges.
    /// </summary>
    [Test]
    public async Task MovingAwayEndsTreatmentAndTheStationRecharges()
    {
        var server = Pair.Server;
        var damage = new DamageSpecifier { DamageDict = { [Piercing] = 30 } };
        var (healerUid, patientUid) = await SpawnHealerAndPatient(_healerProto, damage);

        await InsertOwnHand(healerUid, patientUid);

        var drained = 0f;
        await server.WaitPost(() =>
        {
            drained = PoolAmount(healerUid, 0);
            var transformSystem = server.EntMan.System<SharedTransformSystem>();
            var coordinates = server.EntMan.GetComponent<TransformComponent>(patientUid).Coordinates;
            transformSystem.SetCoordinates(patientUid, coordinates.Offset(new System.Numerics.Vector2(0f, 4f)));
        });

        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(Healer(healerUid).Comp.Patient, Is.Null, "the hand stayed in after walking off");
            Assert.That(Healer(healerUid).Comp.LastPatient, Is.EqualTo(patientUid));
            Assert.That(drained, Is.LessThan(Healer(healerUid).Comp.Pools[0].Capacity), "nothing was drained to recharge");
        });

        await Pair.RunTicksSync(SecondsToTicks(0.5f));

        await server.WaitAssertion(() =>
        {
            Assert.That(PoolAmount(healerUid, 0), Is.GreaterThan(drained), "the station never recharged");
            Assert.That(PoolAmount(healerUid, 0), Is.LessThan(Healer(healerUid).Comp.Pools[0].Capacity), "the test station recharged too fast to see");
            Assert.That(server.EntMan.HasComponent<KsActiveWallHealerComponent>(healerUid), Is.True, "the server stopped watching a recharging station");
        });

        // From empty, the test station's rate fills it in ten seconds.
        await Pair.RunTicksSync(SecondsToTicks(1f / Healer(healerUid).Comp.RechargeRate));

        await server.WaitAssertion(() =>
        {
            Assert.That(PoolAmount(healerUid, 0), Is.EqualTo(Healer(healerUid).Comp.Pools[0].Capacity), "the station didn't recharge to full");
            Assert.That(server.EntMan.HasComponent<KsActiveWallHealerComponent>(healerUid), Is.False, "the server still watches a full, idle station");
        });
    }

    /// <summary>
    ///     A variant's <see cref="KsWallHealerComponent.CasingState"/> replaces the casing on the client, and a station
    ///         without one keeps its sprite's own. Its <see cref="KsWallHealerComponent.CasingLightsState"/> shows both
    ///         halves of the casing lights, and a station without one shows neither.
    /// </summary>
    [Test]
    public async Task CasingFollowsTheVariant()
    {
        var testMap = await Pair.CreateTestMap();

        await AssertCasingFollowsTheVariant(testMap, EmergencyHealerProto, isVariant: true);
        await AssertCasingFollowsTheVariant(testMap, StandardHealerProto, isVariant: false);
    }

    private async Task AssertCasingFollowsTheVariant(TestMapData testMap, EntProtoId prototype, bool isVariant)
    {
        EntityUid serverUid = default;
        await Pair.Server.WaitPost(() => serverUid = Pair.Server.EntMan.SpawnAtPosition(prototype, testMap.GridCoords));
        await Pair.RunTicksSync(5);

        var client = Pair.Client;
        var clientUid = client.EntMan.GetEntity(Pair.Server.EntMan.GetNetEntity(serverUid));
        await client.WaitAssertion(() =>
        {
            var spriteSystem = client.System<SpriteSystem>();

            // The sprite's own casing: that of a station whose components haven't started, which is when the variant's is set.
            var unstartedUid = client.EntMan.CreateEntityUninitialized(prototype);
            client.EntMan.InitializeEntity(unstartedUid);
            var ownState = LayerState(unstartedUid, KsWallHealerVisualLayers.Casing, out _);
            client.EntMan.DeleteEntity(unstartedUid);

            var healerComponent = client.EntMan.GetComponent<KsWallHealerComponent>(clientUid);
            var lightsState = healerComponent.CasingLightsState;
            Assert.That(healerComponent.CasingState, isVariant ? Is.Not.Null.And.Not.EqualTo(ownState) : Is.Null,
                $"precondition: whether {prototype} has a casing state of its own, other than its sprite's {ownState}");
            Assert.That(lightsState, isVariant ? Is.Not.Null : Is.Null, $"precondition: whether {prototype} has casing lights");

            Assert.That(LayerState(clientUid, KsWallHealerVisualLayers.Casing, out _), Is.EqualTo(healerComponent.CasingState ?? ownState),
                $"{prototype} shows the wrong casing");

            foreach (var key in new[] { KsWallHealerVisualLayers.CasingLights, KsWallHealerVisualLayers.CasingLightsUnshaded })
            {
                var state = LayerState(clientUid, key, out var visible);
                Assert.That(visible, Is.EqualTo(lightsState != null), $"{prototype}: {key} visibility");
                if (lightsState != null)
                    Assert.That(state, Is.EqualTo(lightsState), $"{prototype}: {key} state");
            }

            string? LayerState(EntityUid uid, KsWallHealerVisualLayers key, out bool visible)
            {
                var entity = (uid, client.EntMan.GetComponent<SpriteComponent>(uid));
                Assert.That(spriteSystem.LayerMapTryGet(entity, key, out var layerIndex, false), $"{prototype} has no {key} layer");
                Assert.That(spriteSystem.TryGetLayer(entity, layerIndex, out var layer, false), $"{prototype} has no {key} layer");
                visible = layer!.Visible;
                return spriteSystem.LayerGetRsiState(entity, layerIndex).Name;
            }
        });
    }

    /// <summary>
    ///     Taking a supply hands over one of a stocked stack and leaves the rest of it in the station.
    /// </summary>
    [Test]
    public async Task TakingASupplyHandsOverOneOfTheStack()
    {
        var server = Pair.Server;
        var (healerUid, userUid) = await SpawnHealerAndPatient(_healerProto, new DamageSpecifier());
        const int stocked = 3;

        await server.WaitPost(() =>
        {
            var stackUid = server.EntMan.SpawnAtPosition(GauzeProto, server.EntMan.GetComponent<TransformComponent>(healerUid).Coordinates);
            server.EntMan.System<SharedStackSystem>().SetCount(new Entity<StackComponent?>(stackUid, null), stocked);
            var containerSystem = server.EntMan.System<SharedContainerSystem>();
            var container = containerSystem.GetContainer(healerUid, Healer(healerUid).Comp.SupplyContainerId);
            Assert.That(containerSystem.Insert(stackUid, container), Is.True);
        });

        await server.WaitPost(() =>
            Assert.That(server.EntMan.System<KsWallHealerSystem>().TryTakeSupply(Healer(healerUid), userUid), Is.True));

        await Pair.RunTicksSync(1);

        await server.WaitAssertion(() =>
        {
            var wallHealerSystem = server.EntMan.System<KsWallHealerSystem>();
            var heldUid = server.EntMan.System<SharedHandsSystem>().GetActiveItem(userUid);
            Assert.That(heldUid, Is.Not.Null, "nothing was handed over");
            Assert.That(server.EntMan.System<SharedStackSystem>().GetCount(heldUid!.Value), Is.EqualTo(1));
            Assert.That(wallHealerSystem.GetSupplyCount(Healer(healerUid)), Is.EqualTo(stocked - 1));
        });
    }
}
