using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Jittering;
using Content.Shared.Implants.Components;
using Content.Shared.Radio.Components;
using Content.Shared.Storage;
using Content.Shared.Stunnable;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodInfectorSystem))]
public sealed class KsFloodInfectionTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    // The forms that the Flood tests use, with every number they depend on. Shared by the other Flood fixtures.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodInfector
  id: KsTestFloodInfector
  components:
  - type: KsFloodInfector
    latchRange: 1.5
    latchCooldown: 1
    biteInterval: 60
    biteDamage:
      types:
        Blunt: 1
    conversionTime: 60
    reanimateRange: 2
  - type: KsFloodInfectorSeek
    interval: 0.5
  - type: KsFloodSwarm
    maxMembers: 6
    mergeInterval: 0
    mergeRange: 1
  - type: MobThresholds
    thresholds:
      0: Alive
      10: Dead
  - type: MovementSpeedModifier
    baseWalkSpeed: 6
    baseSprintSpeed: 6
  - type: MeleeWeapon
    range: 1.5
    angle: 60
    damage:
      types:
        Blunt: 1

- type: entity
  parent: KsTestFloodInfector
  id: KsTestFloodQuickInfector
  components:
  - type: KsFloodInfector
    conversionTime: 3

- type: entity
  parent: KsFloodCombat
  id: KsTestFloodCombat
  components:
  - type: MeleeWeapon
    range: 1.5
    angle: 60
    attackRate: 0.5
    damage:
      types:
        Blunt: 15

- type: entity
  parent: KsFloodStalker
  id: KsTestFloodStalker
  components:
  - type: KsFloodForm
    convertedHealthMultiplier: 2

- type: entity
  parent: KsFloodCarrier
  id: KsTestFloodCarrier
  components:
  - type: KsFloodCarrier
    infectorPrototype: KsTestFloodInfector
    infectors:
      min: 3
      max: 3
  - type: MeleeWeapon
    range: 1.5
    angle: 60
    damage:
      types:
        Blunt: 5
";

    private readonly EntProtoId Infector = "KsTestFloodInfector";
    private readonly EntProtoId _quickInfector = "KsTestFloodQuickInfector";
    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId Combat = "KsTestFloodCombat";
    private static readonly EntProtoId Borg = "BorgChassisGeneric";

    // Room in the hive for every form these make, whatever its cap is tuned to.
    [SetUp]
    public async Task MakeRoomInTheHive()
    {
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // No setter.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = 10;
#pragma warning restore RA0002
        });
    }

    [Test]
    public async Task APersonUnderSiliconLawsCanBeInfectedAndABorgCannot()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var human = SSpawnAtPosition(Human, center);
            var borg = SSpawnAtPosition(Borg, center);
            var infector = SSpawnAtPosition(Infector, center);
            var component = SComp<KsFloodInfectorComponent>(infector);
            var infectors = SEntMan.System<KsFloodInfectorSystem>();
            // As the admin smite that gives a person laws does.
            SEntMan.EnsureComponent<SiliconLawBoundComponent>(human);

            Assert.That(infectors.TryLatch((infector, component), borg), Is.False, "A borg was infected.");
            Assert.That(infectors.TryLatch((infector, component), human), Is.True, "Laws made a person immune.");
        });
    }

    [Test]
    public async Task InfectorSeeksOnlyAvailableCorpses()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var infector = SSpawnAtPosition(Infector, center);
            var human = SSpawnAtPosition(Human, center);
            var flood = SSpawnAtPosition(Combat, center);
            var state = SEntMan.System<MobStateSystem>();
            var utility = SEntMan.System<NPCUtilitySystem>();
            var board = SComp<HTNComponent>(infector).Blackboard;

            state.ChangeMobState(flood, MobState.Dead);
            Assert.That(utility.GetEntities(board, "KsFloodNearbyCorpses").Entities, Is.Empty);

            state.ChangeMobState(human, MobState.Dead);
            Assert.That(utility.GetEntities(board, "KsFloodNearbyCorpses").GetHighest(), Is.EqualTo(human));

            state.ChangeMobState(human, MobState.Alive);
            Assert.That(utility.GetEntities(board, "KsFloodNearbyCorpses").Entities, Is.Empty);

            state.ChangeMobState(human, MobState.Dead);
            SEntMan.QueueDeleteEntity(human);
            Assert.That(utility.GetEntities(board, "KsFloodNearbyCorpses").Entities, Is.Empty);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task StunnedInfectorCannotLatchOrReanimate(bool reanimate)
    {
        var map = await Pair.CreateTestMap();
        EntityUid infector = default;
        EntityUid corpse = default;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            infector = SSpawnAtPosition(Infector, center);
            // Exercise the automatic scan independently of the HTN planner.
            SEntMan.RemoveComponent<HTNComponent>(infector);
            corpse = SSpawnAtPosition(reanimate ? Combat : Human, center);
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            SEntMan.EnsureComponent<StunnedComponent>(infector);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(corpse), Is.True);
            Assert.That(SEntMan.EntityExists(infector), Is.True);
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null);
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(corpse), Is.False);
            SEntMan.RemoveComponent<StunnedComponent>(infector);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            if (reanimate)
            {
                Assert.That(SEntMan.EntityExists(corpse), Is.False);
                Assert.That(SEntMan.EntityExists(infector), Is.False);
            }
            else
            {
                Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(corpse));
                Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatchedTo(infector, corpse), Is.True);
            }
        });
    }

    [Test]
    public async Task FallenCombatCanOnlyBeReanimatedOnce()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var corpse = SSpawnAtPosition(Combat, center);
            var states = SEntMan.System<MobStateSystem>();
            states.ChangeMobState(corpse, MobState.Dead);
            var first = SSpawnAtPosition(Infector, center);
            var revive = new KsFloodReanimateActionEvent { Performer = first };
            SEntMan.EventBus.RaiseLocalEvent(first, revive);
            Assert.That(revive.Handled, Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(first), Is.True);

            var found = false;
            var forms = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
            while (forms.MoveNext(out var uid, out var form))
            {
                if (!SEntMan.HasComponent<KsFloodSpentComponent>(uid))
                    continue;
                found = true;
                Assert.That(states.IsAlive(uid), Is.True);
                states.ChangeMobState(uid, MobState.Dead);
                break;
            }

            Assert.That(found, Is.True);
            var second = SSpawnAtPosition(Infector, center);
            var again = new KsFloodReanimateActionEvent { Performer = second };
            SEntMan.EventBus.RaiseLocalEvent(second, again);
            Assert.That(again.Handled, Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(second), Is.False);
        });
    }

    [Test]
    public async Task LivingHostCanShakeOffInfector()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        await Server.WaitAssertion(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(infector, true);
            var weapon = SComp<MeleeWeaponComponent>(infector);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                infector, infector, weapon, human), Is.True);
            Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatched(infector), Is.True);
            Assert.That(SComp<KsFloodInfectorComponent>(infector).ConvertAt, Is.Null);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);

            var resist = new KsFloodResistActionEvent { Performer = human };
            SEntMan.EventBus.RaiseLocalEvent(human, resist);
            Assert.That(resist.Handled, Is.True);
            Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatched(infector), Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null);
        });
    }

    [TestCase(MobState.Critical)]
    [TestCase(MobState.Dead)]
    public async Task ShakeOffGoesWhileTheHostIsDown(MobState down)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var human = SSpawnAtPosition(Human, center);
            var infector = SSpawnAtPosition(Infector, center);
            var states = SEntMan.System<MobStateSystem>();
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch(
                (infector, SComp<KsFloodInfectorComponent>(infector)), human), Is.True);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);

            states.ChangeMobState(human, down);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Null,
                "a host that is down can't use the action");

            states.ChangeMobState(human, MobState.Alive);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null,
                "a host back up gets the action back");
        });
    }

    [Test]
    public async Task HostIsOnlyToldToResistOnceItIsUp()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var human = SSpawnAtPosition(Human, center);
            var infector = SSpawnAtPosition(Infector, center);
            var states = SEntMan.System<MobStateSystem>();
            states.ChangeMobState(human, MobState.Critical);
            var infectors = SEntMan.System<KsFloodInfectorSystem>();
            Assert.That(infectors.TryLatch((infector, SComp<KsFloodInfectorComponent>(infector)), human), Is.True);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Null,
                "a host in critical condition can't use the action");

            states.ChangeMobState(human, MobState.Alive);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);
        });
    }

    [Test]
    public async Task HostFallingIntoCritDoesNotDelayTheNextBite()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        KsFloodInfectorComponent component = default!;
        TimeSpan nextBite = default;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            human = SSpawnAtPosition(Human, center);
            var infector = SSpawnAtPosition(Infector, center);
            component = SComp<KsFloodInfectorComponent>(infector);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch((infector, component), human), Is.True);
            nextBite = component.NextBite;
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<MobStateSystem>().ChangeMobState(human, MobState.Critical);
            Assert.That(component.NextBite, Is.EqualTo(nextBite), "the bite timer restarted");
        });
    }

    [TestCase("KsFloodArmed", "WeaponPistolMk58")]
    [TestCase("KsFloodRocket", "KsFloodLauncher")]
    public async Task ArmedFormsStartWithTheirWeaponInHand(string form, string weapon)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var armed = SEntMan.SpawnAtPosition(form, map.GridCoords);
            var held = SEntMan.System<SharedHandsSystem>().EnumerateHeld(armed)
                .Select(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID);
            Assert.That(held, Is.EquivalentTo(new[] { weapon }));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RemovingAnInfectorFormReleasesItsLivingHost(bool removeHost)
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        EntityUid resist = default;
        await Server.WaitAssertion(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(infector, true);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                infector, infector, SComp<MeleeWeaponComponent>(infector), human), Is.True);
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.True);

            resist = SComp<KsFloodHostComponent>(human).ResistAction!.Value;
            if (removeHost)
                SEntMan.RemoveComponent<KsFloodHostComponent>(human);
            else
                SEntMan.RemoveComponent<KsFloodInfectorComponent>(infector);

            Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatched(infector), Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SEntMan.HasComponent<KsFloodLatchedComponent>(infector), Is.False);
            foreach (var action in SEntMan.System<SharedActionsSystem>().GetActions(human))
                Assert.That(action.Owner, Is.Not.EqualTo(resist));
        });
    }

    [Test]
    public async Task DetachingCancelsCorpseConversion()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        await Server.WaitPost(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<MobStateSystem>().ChangeMobState(human, MobState.Dead);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var parasite = SComp<KsFloodInfectorComponent>(infector);
            Assert.That(parasite.Host, Is.EqualTo(human));
            var firstDeadline = parasite.ConvertAt;
            Assert.That(firstDeadline, Is.Not.Null);
            var states = SEntMan.System<MobStateSystem>();
            states.ChangeMobState(human, MobState.Alive);
            Assert.That(parasite.ConvertAt, Is.Null);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);
            states.ChangeMobState(human, MobState.Dead);
            Assert.That(parasite.ConvertAt, Is.GreaterThan(firstDeadline));
            var latch = SEntMan.System<KsFloodLatchSystem>();
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(infector), Is.False, "It can walk off its corpse.");
            Assert.That(latch.IsLatchedTo(infector, human), Is.True);
            latch.Detach(infector);
            Assert.That(parasite.Host, Is.Null);
            Assert.That(parasite.ConvertAt, Is.Null);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(human), Is.True);
        });
    }

    [Test]
    public async Task DeadHumanConvertsOnlyAfterTheFullLatch()
    {
        var map = await Pair.CreateTestMap();
        EntityUid human = default;
        EntityUid infector = default;
        EntityUid radio = default;
        EntityUid storage = default;
        EntityUid pen = default;
        await Server.WaitPost(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            human = SSpawnAtPosition(Human, center);
            var implants = SEntMan.System<SharedSubdermalImplantSystem>();
            radio = implants.AddImplant(human, "RadioImplant")!.Value;
            storage = implants.AddImplant(human, "StorageImplant")!.Value;
            pen = SSpawnAtPosition("Pen", center);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(storage, pen, out _, playSound: false), Is.True);
            SEntMan.System<MobStateSystem>().ChangeMobState(human, MobState.Dead);
            infector = SSpawnAtPosition(_quickInfector, center);
        });

        // Most of the way through the three seconds of the conversion.
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(human));
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(infector), Is.False, "It can walk off its corpse.");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(human), Is.False);
            Assert.That(SEntMan.EntityExists(infector), Is.False);
            var forms = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
            Assert.That(forms.MoveNext(out var converted, out var combat), Is.True);
            Assert.That(combat!.Form, Is.EqualTo(KsFloodFormKind.Combat));
            Assert.That(SComp<SubdermalImplantComponent>(radio).ImplantedEntity, Is.EqualTo(converted));
            Assert.That(SComp<SubdermalImplantComponent>(storage).ImplantedEntity, Is.EqualTo(converted));
            Assert.That(SComp<ActiveRadioComponent>(converted).Channels.Contains("Syndicate"), Is.True);
            Assert.That(SComp<StorageComponent>(storage).StoredItems.ContainsKey(pen), Is.True);
            Assert.That(forms.MoveNext(out _, out _), Is.False);
        });
    }

    [Test]
    public async Task SwarmPreservesWoundsAndLosesMembers()
    {
        var map = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;
        FixedPoint2 unitHealth = default;
        var thresholds = SEntMan.System<MobThresholdSystem>();
        var damage = SEntMan.System<DamageableSystem>();
        await Server.WaitPost(() =>
        {
            first = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            second = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(first);
            SEntMan.RemoveComponent<HTNComponent>(second);
            unitHealth = thresholds.GetThresholdForState(first, MobState.Dead);
            damage.SetDamage(first, new DamageSpecifier { DamageDict = { ["Blunt"] = unitHealth * 0.4f } });
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        EntityUid swarm = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(first), Is.Not.EqualTo(SEntMan.EntityExists(second)));
            swarm = SEntMan.EntityExists(first) ? first : second;
            Assert.That(SComp<KsFloodSwarmComponent>(swarm).Members, Is.EqualTo(2));
            Assert.That(thresholds.GetThresholdForState(swarm, MobState.Dead), Is.EqualTo(unitHealth * 2));
            Assert.That(damage.GetPositiveDamage((swarm, SComp<DamageableComponent>(swarm))).GetTotal(), Is.EqualTo(unitHealth * 0.4f));
            damage.SetDamage(swarm, new DamageSpecifier { DamageDict = { ["Blunt"] = unitHealth } });

            // At once, not on some later update.
            Assert.That(SComp<KsFloodSwarmComponent>(swarm).Members, Is.EqualTo(1));
            Assert.That(thresholds.GetThresholdForState(swarm, MobState.Dead), Is.EqualTo(unitHealth));
            Assert.That(damage.GetPositiveDamage((swarm, SComp<DamageableComponent>(swarm))).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(swarm), Is.True);
        });
    }

    [Test]
    public async Task AiInfectorLetsGoWhileTheHiveIsFull()
    {
        var map = await Pair.CreateTestMap();
        var hive = SEntMan.System<KsFloodHiveSystem>();
        EntityUid corpse = default;
        EntityUid infector = default;
        const int cap = 10;
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // Room for the form, whatever the hive allows by default.
            hive.EnsureHive().Comp.PopulationCap = cap;
#pragma warning restore RA0002
            corpse = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(corpse));
            Assert.That(SEntMan.HasComponent<JitteringComponent>(corpse), Is.True, "The corpse lies still.");
#pragma warning disable RA0002 // Fill the hive, and skip most of the conversion.
            hive.EnsureHive().Comp.PopulationCap = 0;
            SComp<KsFloodInfectorComponent>(infector).ConvertAt = Server.Timing.CurTime;
#pragma warning restore RA0002
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null, "It stayed on a corpse it can't convert.");
            Assert.That(SEntMan.HasComponent<JitteringComponent>(corpse), Is.False, "The corpse went on jittering.");
        });

        var pause = (int)((SComp<KsFloodInfectorComponent>(infector).LatchCooldown.TotalSeconds + 1) * Server.Timing.TickRate);
        await Pair.RunTicksSync(pause);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null, "It went back to a corpse it can't convert.");
#pragma warning disable RA0002
            hive.EnsureHive().Comp.PopulationCap = cap;
#pragma warning restore RA0002
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(corpse), "It ignores the corpse now that there is room."));
    }

    [Test]
    public async Task AiInfectorLeavesACorpseWhileAnEnemyIsBesideIt()
    {
        var map = await Pair.CreateTestMap();
        EntityUid enemy = default;
        EntityUid corpse = default;
        EntityUid infector = default;
        await Server.WaitPost(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            enemy = SSpawnAtPosition(Human, center);
            corpse = SSpawnAtPosition(Human, center);
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            infector = SSpawnAtPosition(Infector, center);
            // Only what it does by itself, without its planner attacking the enemy.
            SEntMan.System<NPCSystem>().SleepNPC(infector);
            SEntMan.System<NPCSystem>().SetBlackboard(infector, "KsFloodEnemyReach", 1f);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null, "It latched onto a corpse beside a living enemy.");
            SEntMan.DeleteEntity(enemy);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() => Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(corpse)));
    }

    [Test]
    public async Task BitesKeepToTheirInterval()
    {
        var map = await Pair.CreateTestMap();
        var interval = TimeSpan.FromSeconds(0.1);
        const int bites = 6;
        EntityUid human = default;
        await Server.WaitAssertion(() =>
        {
            human = SSpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0.7f, 0.5f)));
            var infector = SSpawnAtPosition(Infector, map.GridCoords.Offset(new Vector2(0.3f, 0.5f)));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            var infectorComponent = SComp<KsFloodInfectorComponent>(infector);
#pragma warning disable RA0002 // Faster than the other tests want.
            infectorComponent.BiteInterval = interval;
            infectorComponent.BiteDamage = new DamageSpecifier { DamageDict = { ["Blunt"] = 1 } };
#pragma warning restore RA0002
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch((infector, infectorComponent), human), Is.True);
        });

        // Each bite may land a tick late.
        await Pair.RunTicksSync((int)(bites * (interval.TotalSeconds * Server.Timing.TickRate + 1)) + 1);
        await Server.WaitAssertion(() =>
            Assert.That((float)SEntMan.System<DamageableSystem>()
                    .GetPositiveDamage((human, SComp<DamageableComponent>(human))).DamageDict["Blunt"],
                Is.InRange(bites, bites * 2), "Bites did not keep to their interval."));
    }
}
