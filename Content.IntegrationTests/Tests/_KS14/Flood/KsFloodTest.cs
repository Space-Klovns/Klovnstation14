using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Npc;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Buckle;
using Content.Shared.Actions;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Radio.Components;
using Content.Shared.Storage;
using Content.Shared.Stunnable;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Trigger.Systems;
using Content.Shared.Tools.Systems;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Content.Shared.Doors;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodEvolutionSystem))]
public sealed class KsFloodTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Scout = "KsFloodScout";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    private static readonly EntProtoId Carrier = "KsFloodCarrier";
    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Spores = "KsFloodSpores";
    private static readonly EntProtoId Door = "KsFloodDoor";

    private int CountInfectors()
    {
        var total = 0;
        var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var form))
        {
            if (form.Form == KsFloodFormKind.Infector && !SEntMan.IsQueuedForDeletion(uid))
                total += SEntMan.System<KsFloodSwarmSystem>().GetMembers(uid);
        }

        return total;
    }

    [Test]
    public async Task CameraCanMoveButCannotLeaveCarpet()
    {
        var map = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        var transform = SEntMan.System<SharedTransformSystem>();
        EntityUid view = default;
        EntityCoordinates second = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var first = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(0, 0));
            second = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(1, 0));
            SSpawnAtPosition("KsFloodFloor", first);
            SSpawnAtPosition("KsFloodFloor", second);
            view = SSpawnAtPosition("KsFloodView", first);
            var mover = SComp<Content.Shared.Movement.Components.InputMoverComponent>(view);
            Assert.That(mover.CanMove, Is.True);
            mover.HeldMoveButtons = Content.Shared.Movement.Systems.MoveButtons.Right;
        });
        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
            Assert.That(transform.InRange(SComp<TransformComponent>(view).Coordinates, second, 0.1f), Is.True));
    }

    [Test]
    public async Task FloodPrioritizesMeleeThenGrenadesOverGuns()
    {
        var map = await Pair.CreateTestMap();
        var flood = SEntMan.System<KsFloodWeaponSystem>();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(Combat, map.GridCoords);
            var gun = SSpawnAtPosition("WeaponPistolMk58", map.GridCoords);
            var grenade = SSpawnAtPosition("GrenadeFlashBang", map.GridCoords);
            var axe = SSpawnAtPosition("FireAxe", map.GridCoords);
            Assert.That(flood.WeaponUpgradeScore(mob, axe), Is.GreaterThan(flood.WeaponUpgradeScore(mob, grenade)));
            Assert.That(flood.WeaponUpgradeScore(mob, grenade), Is.GreaterThan(flood.WeaponUpgradeScore(mob, gun)));
            Assert.That(flood.WeaponUpgradeScore(mob, gun), Is.GreaterThan(0));
            Assert.That(SEntMan.HasComponent<Content.Shared.Prying.Components.PryingComponent>(mob), Is.True);
        });
    }

    [TestCase(0, 0, 0)]
    [TestCase(20, 0, 1)]
    [TestCase(0, 5, 2)]
    [TestCase(150, 0, 3)]
    [TestCase(0, 12, 3)]
    public async Task InfestationMilestones(int biomass, int infections, int stage)
        => await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodHiveSystem>().GetStage(biomass, infections), Is.EqualTo(stage)));

    [TestCase("KsFloodArmed")]
    [TestCase("KsFloodRocket")]
    public async Task AdminFormStartsHoldingItsWeapon(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(prototype, map.GridCoords);
            var held = SEntMan.System<SharedHandsSystem>().GetActiveItem(mob);
            Assert.That(held, Is.Not.Null);
            SEntMan.DeleteEntity(mob);
            Assert.That(SEntMan.EntityExists(held!.Value), Is.False);
        });
    }

    [Test]
    public async Task CombatIgnoresWeakToolsAndSelectsFireAxe()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var combat = SSpawnAtPosition(Combat, center);
            var board = SComp<HTNComponent>(combat).Blackboard;
            var utility = SEntMan.System<NPCUtilitySystem>();
            SSpawnAtPosition("Crowbar", center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").Entities, Is.Empty);
            var axe = SSpawnAtPosition("FireAxe", center);
            Assert.That(utility.GetEntities(board, "NearbyMeleeWeapons").GetHighest(), Is.EqualTo(axe));
        });
    }

    [Test]
    public async Task CombatRetreatEndsWhenItsGrenadeIsGone()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var combat = SSpawnAtPosition(Combat, center);
            var other = SSpawnAtPosition(Combat, center);
            var grenade = SSpawnAtPosition("ExGrenade", center);
            var system = SEntMan.System<KsFloodWeaponSystem>();

            system.NoteThrownGrenade(combat, grenade);
            Assert.That(system.IsEvadingGrenade(combat), Is.False, "An unprimed grenade is not a reason to retreat.");
            Assert.That(SEntMan.System<TriggerSystem>().ActivateTimerTrigger(grenade, combat), Is.True);
            Assert.That(system.IsEvadingGrenade(combat), Is.True);
            Assert.That(system.IsEvadingGrenade(other), Is.False, "An unrelated combat form does not inherit the thrower's retreat.");

            SEntMan.QueueDeleteEntity(grenade);
            Assert.That(system.IsEvadingGrenade(combat), Is.False);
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
                Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.True);
            }
        });
    }

    [Test]
    public async Task VentTravelRechecksNetworkAndWeldsBeforeEmerging()
    {
        var map = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        var transform = SEntMan.System<SharedTransformSystem>();
        var vents = SEntMan.System<KsFloodVentSystem>();
        var weld = SEntMan.System<WeldableSystem>();
        EntityUid infector = default;
        EntityUid entry = default;
        EntityUid exit = default;
        EntityUid disconnected = default;
        EntityCoordinates start = default;
        EntityCoordinates destination = default;

        await Server.WaitPost(() =>
        {
            for (var x = 0; x <= 1; x++)
            for (var y = 0; y <= 3; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            EntityCoordinates At(int x, int y) =>
                maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            // Gas unary devices face south at rotation zero. The two vents
            // face each other with two straight pipe segments between them.
            entry = SEntMan.Spawn("GasVentPump", transform.ToMapCoordinates(At(0, 3)), rotation: Angle.Zero);
            SEntMan.Spawn("GasPipeStraight", transform.ToMapCoordinates(At(0, 2)), rotation: Angle.Zero);
            SEntMan.Spawn("GasPipeStraight", transform.ToMapCoordinates(At(0, 1)), rotation: Angle.Zero);
            exit = SEntMan.Spawn("GasVentPump", transform.ToMapCoordinates(At(0, 0)), rotation: Angle.FromDegrees(180));
            disconnected = SEntMan.Spawn("GasVentPump", transform.ToMapCoordinates(At(1, 0)), rotation: Angle.Zero);
            start = At(1, 3);
            destination = At(0, 0);
            infector = SSpawnAtPosition(Infector, start);
            SEntMan.RemoveComponent<HTNComponent>(infector);
        });

        // Let the normal node system join the pipes, as with placed station vents.
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(vents.TryStartTravel(infector, entry, disconnected), Is.False);
            Assert.That(vents.TryStartTravel(infector, entry, exit), Is.True);
            Assert.That(vents.TryStartTravel(infector, entry, exit), Is.False);
            Assert.That(transform.InRange(SEntMan.GetComponent<TransformComponent>(infector).Coordinates, start, 0.2f), Is.True);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitPost(() => weld.SetWeldedState(exit, true));
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(transform.InRange(SEntMan.GetComponent<TransformComponent>(infector).Coordinates, start, 0.2f), Is.True);
            Assert.That(vents.TryStartTravel(infector, entry, exit), Is.False);
            weld.SetWeldedState(exit, false);
            Assert.That(vents.TryStartTravel(infector, entry, exit), Is.True);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() =>
            Assert.That(transform.InRange(SEntMan.GetComponent<TransformComponent>(infector).Coordinates, destination, 0.2f), Is.True));
    }

    [Test]
    public async Task CarrierCannotReleaseTwiceOrOverfillTheHive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            for (var i = 0; i < 29; i++)
                SSpawnAtPosition(Infector, center);

            var carrier = SSpawnAtPosition(Carrier, center);
            var release = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, release);
            Assert.That(release.Handled, Is.True);
            Assert.That(CountInfectors(), Is.EqualTo(30));

            var repeat = new KsFloodRuptureActionEvent { Performer = carrier };
            SEntMan.EventBus.RaiseLocalEvent(carrier, repeat);
            Assert.That(repeat.Handled, Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(30));
        });
    }

    [Test]
    public async Task SporesWarnBeforeReleasingFourInfectors()
    {
        var map = await Pair.CreateTestMap();
        EntityUid trap = default;
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            trap = SSpawnAtPosition(Spores, center);
            var human = SSpawnAtPosition(Human, center);
            var attempt = new StepTriggerAttemptEvent { Source = trap, Tripper = human };
            SEntMan.EventBus.RaiseLocalEvent(trap, ref attempt);
            Assert.That(attempt.Continue, Is.True);
            var step = new StepTriggeredOnEvent(trap, human);
            SEntMan.EventBus.RaiseLocalEvent(trap, ref step);
            Assert.That(SComp<KsFloodSporeTrapComponent>(trap).BurstAt, Is.Not.Null);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() => Assert.That(CountInfectors(), Is.Zero));
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), Is.False);
            Assert.That(CountInfectors(), Is.EqualTo(4));
        });
    }

    [Test]
    public async Task BiomassIsRemovedWhenItsSupportingFloorDisappears()
    {
        var map = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        EntityUid growth = default;
        EntityUid carpet = default;
        await Server.WaitAssertion(() =>
        {
            var tile = new Vector2i(1, 0);
            maps.SetTile(map.Grid, tile, map.Tile.Tile);
            var center = maps.GridTileToLocal(map.Grid, map.Grid.Comp, tile);
            carpet = SSpawnAtPosition("KsFloodFloor", center);
            growth = SSpawnAtPosition(Growth, center);
            Assert.That(SEntMan.GetComponent<TransformComponent>(growth).Anchored, Is.True);
            maps.SetTile(map.Grid, tile, Tile.Empty);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(growth), Is.False);
            Assert.That(SEntMan.EntityExists(carpet), Is.False);
        });
    }

    [Test]
    public async Task OnlyFloodCanOpenLivingDoors()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var door = SSpawnAtPosition(Door, center);
            var denied = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Human, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, denied);
            Assert.That(denied.Cancelled, Is.True);
            var allowed = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Combat, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, allowed);
            Assert.That(allowed.Cancelled, Is.False);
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
                if (!form.Reanimated)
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
    public async Task CrowdingInterruptsTheCarrierWarning()
    {
        var map = await Pair.CreateTestMap();
        var growths = SEntMan.System<KsFloodGrowthSystem>();
        var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
        EntityUid nest = default;
        EntityUid last = default;
        await Server.WaitAssertion(() =>
        {
            nest = SSpawnAtPosition(Growth, center);
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.EqualTo(120));
#pragma warning disable RA0002 // Skip most of the countdown.
            growth.NextSpawn = Server.Timing.CurTime + TimeSpan.FromSeconds(1);
            growth.Warned = true;
#pragma warning restore RA0002
            for (var i = 0; i < 3; i++)
            {
                last = SSpawnAtPosition(Constructor, center);
                SEntMan.RemoveComponent<HTNComponent>(last);
            }
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.Crowded));
            Assert.That(growth.Warned, Is.False);
            Assert.That(growth.Offspring, Is.Empty);
            SEntMan.DeleteEntity(last);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Hold, Is.EqualTo(KsFloodSpawnHold.None));
            Assert.That(growth.Warned, Is.True);
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(9, 10));
            Assert.That(growth.Offspring, Is.Empty);

            // Advance just the nest to the end of the replacement warning.
#pragma warning disable RA0002
            growth.NextSpawn = Server.Timing.CurTime;
#pragma warning restore RA0002
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var growth = SComp<KsFloodGrowthComponent>(nest);
            Assert.That(growth.Offspring, Has.Count.EqualTo(1));
            Assert.That(SComp<KsFloodFormComponent>(growth.Offspring[0]).Form, Is.EqualTo(KsFloodFormKind.Carrier));
            Assert.That(growth.Warned, Is.False);
            Assert.That(growths.GetSecondsLeft((nest, growth)), Is.InRange(119, 120));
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
            Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.True);
            Assert.That(SComp<KsFloodInfectorComponent>(infector).ConvertAt, Is.Null);
            Assert.That(SComp<KsFloodHostComponent>(human).ResistAction, Is.Not.Null);

            var resist = new KsFloodResistActionEvent { Performer = human };
            SEntMan.EventBus.RaiseLocalEvent(human, resist);
            Assert.That(resist.Handled, Is.True);
            Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.Null);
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

            Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(infector), Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(human), Is.False);
            Assert.That(SEntMan.HasComponent<StrapComponent>(human), Is.False);
            foreach (var action in SEntMan.System<SharedActionsSystem>().GetActions(human))
                Assert.That(action.Owner, Is.Not.EqualTo(resist));
        });
    }

    [Test]
    public async Task ScoutReservesLeadershipUntilRemoved()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var scout = SSpawnAtPosition(Scout, map.GridCoords);
            var candidate = SSpawnAtPosition(Constructor, map.GridCoords);
            var promote = KsFloodTest.CreatePromotion(candidate);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.False);

            var place = new KsFloodPlaceActionEvent { Performer = scout };
            SEntMan.EventBus.RaiseLocalEvent(scout, place);
            Assert.That(place.Handled, Is.False, "An unoccupied scout cannot place an overseer.");

            SEntMan.QueueDeleteEntity(scout);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(candidate), Is.True);
        });
    }

    [Test]
    public async Task UnbucklingCancelsCorpseConversion()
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
            var buckle = SEntMan.System<SharedBuckleSystem>();
            Assert.That(buckle.TryUnbuckle(infector, infector, popup: false), Is.False);
            Assert.That(buckle.IsBuckled(infector), Is.True);
            buckle.Unbuckle(infector, null);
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
            infector = SSpawnAtPosition(Infector, center);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 11);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodInfectorComponent>(infector).Host, Is.EqualTo(human));
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryUnbuckle(infector, infector, popup: false), Is.False);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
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
#pragma warning disable RA0002 // Skip the wait before the first merge.
            SComp<KsFloodSwarmComponent>(first).NextMerge = TimeSpan.Zero;
            SComp<KsFloodSwarmComponent>(second).NextMerge = TimeSpan.Zero;
#pragma warning restore RA0002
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
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodSwarmComponent>(swarm).Members, Is.EqualTo(1));
            Assert.That(thresholds.GetThresholdForState(swarm, MobState.Dead), Is.EqualTo(unitHealth));
            Assert.That(damage.GetPositiveDamage((swarm, SComp<DamageableComponent>(swarm))).GetTotal(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(swarm), Is.True);
        });
    }

    internal static KsFloodEvolveActionEvent CreatePromotion(EntityUid candidateUid)
    {
        return new KsFloodEvolveActionEvent
        {
            Performer = candidateUid,
            Prototype = "KsFloodOverseer",
            Forms = [KsFloodFormKind.Constructor],
            NeedsLeadership = true,
        };
    }
}

// Killing an overseer sets a round-wide four-minute lockout. Discard the
// pair so a later test never inherits that round's leadership state.
[TestFixture]
[TestOf(typeof(KsFloodEvolutionSystem))]
public sealed class KsFloodRecoveryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Fresh = true, Dirty = true };

    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    [Test]
    public async Task OverseerDeathBlocksNewlySpawnedSuccessor()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(Overseer, map.GridCoords);
            var first = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.False);
            SEntMan.System<MobStateSystem>().ChangeMobState(overseer, MobState.Dead);
            Assert.That(SComp<KsFloodFormComponent>(first).Silenced, Is.True);

            var candidate = SSpawnAtPosition(Constructor, map.GridCoords);
            Assert.That(SComp<KsFloodFormComponent>(candidate).Silenced, Is.True);
            var promote = KsFloodTest.CreatePromotion(candidate);
            SEntMan.EventBus.RaiseLocalEvent(candidate, promote);
            Assert.That(promote.Handled, Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(candidate), Is.False);
        });
    }
}
