using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Actions.Components;
using Content.Server.Gravity;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server._KS14.Flood.Npc.Weapons;
using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Systems;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Damage;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodAiTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Grenade = "ExGrenade";
    private static readonly EntProtoId FireAxe = "FireAxe";
    private static readonly EntProtoId Pistol = "WeaponPistolMk58";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Infector = "KsFloodInfector";
    private readonly ProtoId<HTNCompoundPrototype> _findWeapon = "KsFloodFindWeapon";

    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId OrdinaryWall = "WallSolid";
    private static readonly EntProtoId ReinforcedWall = "WallReinforced";
    private static readonly EntProtoId FloodWall = "KsFloodWall";
    private static readonly EntProtoId FloodWindow = "KsFloodWindow";
    private static readonly EntProtoId FloodReinforcedWall = "KsFloodReinforcedWall";
    private static readonly EntProtoId ReinforcedBuildAction = "KsFloodActionReinforcedWall";
    private static readonly EntProtoId Grille = "Grille";
    private static readonly EntProtoId Pane = "WindowDirectional";

    private const string WindowRollCooldown = "KsFloodWindowRoll";

    [Test]
    public async Task WindowSmashingSurvivesTheWalk()
    {
        var map = await CreateRoom(10, 3);
        EntityUid form = default;
        EntityUid window = default;
        await Server.WaitPost(() =>
        {
            form = SSpawnAtPosition(Combat, At(map, 0, 1));
            window = SSpawnAtPosition(Window, At(map, 7, 1));
        });

        // Roll until the form decides to go for the window, then leave that one plan to get there.
        await RunUntil(3000, () =>
        {
            if (SComp<TransformComponent>(form).LocalPosition.X > 0.75f)
                return true;

            ClearWindowRoll(form);
            return false;
        });
        await Server.WaitAssertion(() =>
            Assert.That(SComp<TransformComponent>(form).LocalPosition.X, Is.GreaterThan(0.75f), "The form never set off."));

        await RunUntil(240, () => IsDamaged(window));
        await Server.WaitAssertion(() =>
            Assert.That(IsDamaged(window), Is.True, "A form that set off for a window should reach it and hit it."));
    }

    [Test]
    public async Task GuardsDoNotLeaveTheirPostForWindows()
    {
        var map = await CreateRoom(12, 7);
        EntityUid form = default;
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(Growth, At(map, 2, 3));
            form = SSpawnAtPosition(Combat, At(map, 3, 3));
            SSpawnAtPosition(Window, At(map, 9, 3));
            SEntMan.System<KsFloodCoordinationSystem>().CoordinateHive();
        });
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsFloodAssignmentComponent>(form).GuardPosition, Is.Not.Null, "The form should be a guard."));

        var left = false;
        await RunUntil(600, () =>
        {
            ClearWindowRoll(form);
            left |= IsSmashing(form);
            return left;
        });

        await Server.WaitAssertion(() => Assert.That(left, Is.False, "A guard should not abandon its post to break a window."));
    }

    [Test]
    public async Task FormsGetOutOfTheirOwnGrenadeBlast()
    {
        var map = await CreateRoom(21, 21);
        EntityUid form = default;
        EntityUid grenade = default;
        await Server.WaitAssertion(() =>
        {
            // A guard holds its post, so only the danger can move it: an idle form may wander off by chance.
            SSpawnAtPosition(Growth, At(map, 10, 8));
            form = SSpawnAtPosition(Combat, At(map, 10, 10));
            SEntMan.System<KsFloodCoordinationSystem>().CoordinateHive();
            var post = SComp<KsFloodAssignmentComponent>(form).GuardPosition;
            Assert.That(post, Is.Not.Null, "The form should be a guard.");

            SEntMan.System<SharedTransformSystem>().SetCoordinates(form, post!.Value);
            grenade = SSpawnAtPosition(Grenade, post.Value);
            Assert.That(SEntMan.System<NpcGrenadeSystem>().TryThrow(form, grenade, post.Value.Offset(new Vector2(3f, 0f))), Is.True);
        });

        await RunUntil(600, () => SEntMan.Deleted(grenade));
        await RunUntil(5, () => false);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(grenade), Is.True, "The grenade should have gone off.");
            Assert.That(IsDamaged(form), Is.False, "The thrower should have left the blast before it went off.");
        });
    }

    [Test]
    public async Task GuardKeepsItsPostWhenAnotherPasses()
    {
        var map = await CreateRoom(21, 7);
        await Server.WaitAssertion(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            // Spawned first, so it is also assigned first.
            var passer = SSpawnAtPosition(Combat, At(map, 0, 3));
            SSpawnAtPosition(Overseer, At(map, 15, 3));
            var guard = SSpawnAtPosition(Combat, At(map, 13, 3));
            var coordinationSystem = SEntMan.System<KsFloodCoordinationSystem>();

            coordinationSystem.CoordinateHive();
            var post = SComp<KsFloodAssignmentComponent>(guard).GuardPosition;
            Assert.That(post, Is.Not.Null);
            Assert.That(SComp<KsFloodAssignmentComponent>(passer).GuardPosition, Is.Null, "The passer starts out of reach.");

            transformSystem.SetCoordinates(passer, post!.Value);
            coordinationSystem.CoordinateHive();

            Assert.That(SComp<KsFloodAssignmentComponent>(guard).GuardPosition, Is.EqualTo(post), "The post was taken over.");
            Assert.That(SComp<KsFloodAssignmentComponent>(passer).GuardPosition, Is.Not.Null.And.Not.EqualTo(post));
        });
    }

    [Test]
    public async Task GrenadesAreOnlyThrownByThePlanner()
    {
        var map = await CreateRoom(12, 5);
        EntityUid form = default;
        EntityUid grenade = default;
        await Server.WaitAssertion(() =>
        {
            form = SSpawnAtPosition(Combat, At(map, 2, 2));
            var target = SSpawnAtPosition(Human, At(map, 7, 2));
            // Asleep, with a target left over from an earlier plan.
            SEntMan.System<NPCSystem>().SleepNPC(form);
            SComp<HTNComponent>(form).Blackboard.SetValue("Target", target);

            grenade = SSpawnAtPosition(Grenade, At(map, 2, 2));
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(form, grenade), Is.True);
        });

        await RunUntil(90, () => false);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(form, grenade), Is.True,
                "A form that is not planning should not throw."));

        await Server.WaitPost(() => SEntMan.System<NPCSystem>().WakeNPC(form));
        await RunUntil(300, () => SEntMan.Deleted(grenade) || !SEntMan.System<SharedHandsSystem>().IsHolding(form, grenade));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<NpcThrownGrenadeComponent>(grenade), Is.True,
                "A planning form should throw its grenade at an enemy in range."));
    }

    [Test]
    public async Task FormHoldingAGrenadeStillUsesItsMeleeWeapon()
    {
        var map = await CreateRoom(12, 5);
        EntityUid human = default;
        await Server.WaitAssertion(() =>
        {
            var form = SSpawnAtPosition(Combat, At(map, 2, 2));
            human = SSpawnAtPosition(Human, At(map, 3, 2));
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(form, SSpawnAtPosition(FireAxe, At(map, 2, 2))), Is.True);
            var grenade = SSpawnAtPosition(Grenade, At(map, 2, 2));
            Assert.That(handsSystem.TryPickupAnyHand(form, grenade), Is.True);
            Assert.That(handsSystem.IsHolding(form, grenade, out var hand), Is.True);
            handsSystem.TrySetActiveHand(form, hand);
        });

        await RunUntil(300, () => SlashDamage(human) > 0);
        await Server.WaitAssertion(() =>
            Assert.That(SlashDamage(human), Is.GreaterThan(0), "The form should have used its axe, not stood there with a grenade."));
    }

    [Test]
    public async Task GrenadesAreNotThrownIntoOtherForms()
    {
        var map = await CreateRoom(12, 5);
        EntityUid form = default;
        EntityUid grenade = default;
        EntityUid human = default;
        await Server.WaitAssertion(() =>
        {
            form = SSpawnAtPosition(Combat, At(map, 2, 2));
            human = SSpawnAtPosition(Human, At(map, 7, 2));
            SEntMan.EnsureComponent<GodmodeComponent>(human);
            SEntMan.System<NPCSystem>().SleepNPC(SSpawnAtPosition(Combat, At(map, 8, 2)));
            grenade = SSpawnAtPosition(Grenade, At(map, 2, 2));
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(form, grenade), Is.True);
        });

        var thrown = false;
        var reached = false;
        await RunUntil(600, () =>
        {
            thrown |= SEntMan.Deleted(grenade) || SEntMan.HasComponent<NpcThrownGrenadeComponent>(grenade);
            reached |= Distance(form, human) < 2f;
            return thrown || reached;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(thrown, Is.False, "The grenade was thrown at an enemy with another form beside it.");
            Assert.That(reached, Is.True, "The form should have closed in instead.");
        });
    }

    [Test]
    public async Task FightingComesBeforeADistantWeapon()
    {
        var map = await CreateRoom(14, 5);
        await Pair.RunTicksSync(60); // a path to the pistol needs the new floor's navigation data
        EntityUid form = default;
        EntityUid pistol = default;
        EntityUid human = default;
        await Server.WaitPost(() =>
        {
            form = SSpawnAtPosition(Combat, At(map, 4, 2));
            human = SSpawnAtPosition(Human, At(map, 1, 2));
            SEntMan.EnsureComponent<GodmodeComponent>(human);
            pistol = SSpawnAtPosition(Pistol, At(map, 11, 2));
        });

        var armed = false;
        var reached = false;
        await RunUntil(600, () =>
        {
            armed |= SEntMan.System<SharedHandsSystem>().IsHolding(form, pistol);
            reached |= Distance(form, human) < 1.5f;
            return armed || reached;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(armed, Is.False, "The form turned its back on an enemy to fetch a distant weapon.");
            Assert.That(reached, Is.True, "The form should have gone for the enemy.");
        });
    }

    [Test]
    public async Task UnreachableWeaponDoesNotHideAReachableOne()
    {
        var map = await CreateRoom(12, 5);
        EntityUid form = default;
        EntityUid axe = default;
        await Server.WaitPost(() =>
        {
            // The pistol is in plain sight across a gap in the floor.
            map.Grid.Comp.CanSplit = false;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 7; x < 10; x++)
            for (var y = 0; y < 5; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), Tile.Empty);

            form = SSpawnAtPosition(Combat, At(map, 5, 2));
            SSpawnAtPosition(Pistol, At(map, 11, 2));
            axe = SSpawnAtPosition(FireAxe, At(map, 1, 2));
        });

        await RunUntil(600, () => SEntMan.System<SharedHandsSystem>().IsHolding(form, axe));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(form, axe), Is.True,
                "A gun it cannot get to kept the form from the axe behind it."));
    }

    [Test]
    public async Task AWeaponThatCannotBeTakenIsIgnored()
    {
        var map = await CreateRoom(9, 5);
        await Server.WaitAssertion(() =>
        {
            var form = SSpawnAtPosition(Combat, At(map, 1, 2));
            var axe = SSpawnAtPosition(FireAxe, At(map, 6, 2));
            var weaponSystem = SEntMan.System<KsFloodWeaponSystem>();
            var upgrades = new HashSet<EntityUid>();
            weaponSystem.GetUpgrades(form, 8f, upgrades);
            Assert.That(upgrades, Does.Contain(axe));

            // Out of reach, so the pickup fails.
            var pickup = SProtoMan.Index(_findWeapon).Branches[0].Tasks.OfType<HTNPrimitiveTask>().Last().Operator;
            var board = SComp<HTNComponent>(form).Blackboard;
            board.SetValue("KsFloodWeapon", axe);
            Assert.That(pickup.Update(board, 0f), Is.EqualTo(HTNOperatorStatus.Failed));

            upgrades.Clear();
            weaponSystem.GetUpgrades(form, 8f, upgrades);
            Assert.That(upgrades, Does.Not.Contain(axe), "It went straight back for a weapon it could not take.");
        });
    }

    [Test]
    public async Task ConstructorsLeaveAWallAnotherIsConverting()
    {
        var map = await CreateRoom(7, 5);
        EntityUid builder = default;
        EntityUid wall = default;
        await Server.WaitPost(() =>
        {
            builder = SSpawnAtPosition(Constructor, At(map, 2, 2));
            wall = SSpawnAtPosition(OrdinaryWall, At(map, 3, 2));
        });

        await Server.WaitRunTicks(Server.Timing.TickRate * 4);
        await Server.WaitAssertion(() =>
        {
            var utility = SEntMan.System<NPCUtilitySystem>();
            var other = SSpawnAtPosition(Constructor, At(map, 4, 2));
            Assert.That(utility.GetEntities(SComp<HTNComponent>(builder).Blackboard, "KsFloodConvertibleWalls").GetHighest(),
                Is.EqualTo(wall));
            Assert.That(utility.GetEntities(SComp<HTNComponent>(other).Blackboard, "KsFloodConvertibleWalls").GetHighest(),
                Is.Not.EqualTo(wall), "A second constructor took on a wall already being converted.");
        });
    }

    [TestCase(MobState.Critical, 120)]
    [TestCase(MobState.Dead, 250)]
    public async Task InfectorGoesToAndLatchesOntoABodyThatHasBeenDownAWhile(MobState state, int blunt)
    {
        var map = await CreateRoom(10, 5);
        EntityUid body = default;
        EntityUid infector = default;
        await Server.WaitPost(() =>
        {
            body = SSpawnAtPosition(Human, At(map, 8, 2));
            SEntMan.System<DamageableSystem>().SetDamage(body, new DamageSpecifier { DamageDict = { ["Blunt"] = blunt } });
        });

        // Long enough for its physics body to fall asleep.
        await Pair.RunTicksSync(Server.Timing.TickRate * 5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<MobStateComponent>(body).CurrentState, Is.EqualTo(state));
            infector = SSpawnAtPosition(Infector, At(map, 2, 2));
        });

        bool Latched() => SEntMan.System<KsFloodLatchSystem>().IsLatchedTo(infector, body);

        await RunUntil(Server.Timing.TickRate * 8, Latched);
        await Server.WaitAssertion(() => Assert.That(Latched(), Is.True, "It ignored the body."));
    }

    [Test]
    public async Task InfectorFightsAnEnemyInReachBeforeACorpse()
    {
        var map = await CreateRoom(10, 5);
        EntityUid infector = default;
        await Server.WaitPost(() =>
        {
            infector = SSpawnAtPosition(Infector, At(map, 2, 2));
            var corpse = SSpawnAtPosition(Human, At(map, 8, 2));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
        });

        bool SeeksCorpse() => SComp<HTNComponent>(infector).Plan?.Tasks
            .Any(task => task.Operator is MoveToOperator { TargetKey: "KsFloodCorpseCoordinates" }) == true;

        EntityUid enemy = default;
        // An infector's attack is to latch on.
        bool Attacks() => SEntMan.System<KsFloodLatchSystem>().IsLatchedTo(infector, enemy);

        await RunUntil(Server.Timing.TickRate * 3, SeeksCorpse);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SeeksCorpse(), Is.True, "It never set off for the corpse.");
            enemy = SSpawnAtPosition(Human, SComp<TransformComponent>(infector).Coordinates.Offset(new Vector2(0f, 1f)));
        });

        await RunUntil(Server.Timing.TickRate * 3, Attacks);
        await Server.WaitAssertion(() =>
            Assert.That(Attacks(), Is.True, "It walked past the enemy beside it to a corpse."));
    }

    [Test]
    public async Task IdleConstructorConvertsAWindowOverAGrille()
    {
        var map = await CreateRoom(7, 5);
        EntityUid window = default;
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(Constructor, At(map, 2, 2));
            SSpawnAtPosition(Grille, At(map, 4, 2));
            window = SSpawnAtPosition(Window, At(map, 4, 2));
        });

        await RunUntil(Server.Timing.TickRate * 40, () => SEntMan.Deleted(window));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(window), Is.True, "The window was left alone.");
            var converted = false;
            var query = SEntMan.EntityQueryEnumerator<MetaDataComponent>();
            while (query.MoveNext(out _, out var metaDataComponent))
                converted |= metaDataComponent.EntityPrototype?.ID == FloodWindow.Id;
            Assert.That(converted, Is.True, "The window did not become a Flood window.");
        });
    }

    [TestCase("Window", true)]
    [TestCase("TintedWindow", true)]
    [TestCase("ReinforcedWindow", false)]
    [TestCase("PlasmaWindow", false)]
    [TestCase("WindowDiagonal", false)]
    [TestCase("WindowDirectional", false)]
    [TestCase("KsFloodWindow", false)]
    public async Task OnlyOrdinaryWindowsAreConvertible(string prototype, bool convertible)
    {
        var map = await CreateRoom(7, 5);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodWallConversionSystem>().TryGetConversion(SSpawnAtPosition(Constructor, At(map, 1, 2)),
                    SSpawnAtPosition(prototype, At(map, 3, 2)), out _),
                Is.EqualTo(convertible)));
    }

    [Test]
    public async Task IdleConstructorConvertsOrdinaryButNotReinforcedWalls()
    {
        var map = await CreateRoom(7, 5);
        EntityUid normal = default;
        EntityUid reinforced = default;
        await Server.WaitAssertion(() =>
        {
            SSpawnAtPosition(Constructor, At(map, 3, 2));
            normal = SSpawnAtPosition(OrdinaryWall, At(map, 4, 2));
            reinforced = SSpawnAtPosition(ReinforcedWall, At(map, 2, 2));
        });

        await Server.WaitRunTicks(Server.Timing.TickRate * 10);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(normal), Is.False));

        await RunUntil(Server.Timing.TickRate * 15, () => SEntMan.Deleted(normal));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(normal), Is.True, "Ordinary wall should be converted after uninterrupted work.");
            Assert.That(SEntMan.Deleted(reinforced), Is.False);
            var maps = SEntMan.System<SharedMapSystem>();
            Assert.That(maps.GetAnchoredEntities(map.Grid, map.Grid.Comp, new Vector2i(4, 2))
                .Any(uid => SComp<MetaDataComponent>(uid).EntityPrototype?.ID == FloodWall.Id), Is.True);
        });
    }

    [Test]
    public async Task ConstructorPassesOverAWallOnAnotherGrid()
    {
        var map = await CreateRoom(7, 5);
        EntityUid reachable = default;
        await Server.WaitAssertion(() =>
        {
            // A second grid docked to the room's edge, with a wall nearer than the room's own.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var otherGrid = mapSystem.CreateGridEntity(map.MapId);
            mapSystem.SetTile(otherGrid, Vector2i.Zero, map.Tile.Tile);
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            transformSystem.SetWorldPosition(otherGrid, transformSystem.ToWorldPosition(At(map, 7, 2)) - new Vector2(0.5f, 0.5f));
            var elsewhere = SSpawnAtPosition(OrdinaryWall, mapSystem.GridTileToLocal(otherGrid, otherGrid.Comp, Vector2i.Zero));

            var constructor = SSpawnAtPosition(Constructor, At(map, 6, 2));
            reachable = SSpawnAtPosition(OrdinaryWall, At(map, 2, 2));
            Assert.That(Distance(constructor, elsewhere), Is.LessThan(Distance(constructor, reachable)));
            Assert.That(SEntMan.System<NPCUtilitySystem>()
                    .GetEntities(SComp<HTNComponent>(constructor).Blackboard, "KsFloodConvertibleWalls").GetHighest(),
                Is.EqualTo(reachable), "It chose a wall on another grid.");
        });

        await AssertConverts(reachable);
    }

    [Test]
    public async Task ConstructorGivesUpOnAWallItCannotTouch()
    {
        var map = await CreateRoom(7, 5);
        EntityUid reachable = default;
        await Server.WaitPost(() =>
        {
            // Within reach and in plain sight, but behind the pane on the constructor's own tile.
            SSpawnAtPosition(Constructor, At(map, 4, 2));
            var pane = SSpawnAtPosition(Pane, At(map, 4, 2));
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(pane, Direction.East.ToAngle());
            SSpawnAtPosition(OrdinaryWall, At(map, 5, 2));
            reachable = SSpawnAtPosition(OrdinaryWall, At(map, 1, 2));
        });

        await AssertConverts(reachable);
    }

    [Test]
    public async Task ConstructorGivesUpOnAWallItHasNoWayTo()
    {
        var map = await CreateRoom(12, 5);
        EntityUid constructor = default;
        EntityUid unreachable = default;
        EntityUid reachable = default;
        await Server.WaitPost(() =>
        {
            // The nearer wall is in plain sight across a gap in the floor.
            map.Grid.Comp.CanSplit = false;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 7; x < 10; x++)
            for (var y = 0; y < 5; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), Tile.Empty);

            constructor = SSpawnAtPosition(Constructor, At(map, 6, 2));
            unreachable = SSpawnAtPosition(OrdinaryWall, At(map, 10, 2));
            reachable = SSpawnAtPosition(OrdinaryWall, At(map, 1, 2));
        });

        // Only while the unreachable one is still the nearer: wandering off can make the other one nearest by chance.
        bool PassesOverNearerWall() => Distance(constructor, unreachable) < Distance(constructor, reachable) &&
            SEntMan.System<NPCUtilitySystem>()
                .GetEntities(SComp<HTNComponent>(constructor).Blackboard, "KsFloodConvertibleWalls").GetHighest() == reachable;

        var passedOver = false;
        await RunUntil(Server.Timing.TickRate * 20, () => passedOver |= PassesOverNearerWall());
        await Server.WaitAssertion(() =>
            Assert.That(passedOver, Is.True, "It kept choosing the wall it has no way to."));
    }

    [Test]
    public async Task ConstructorIsNotStuckOnManyWallsItHasNoWayTo()
    {
        var map = await CreateRoom(17, 9);
        EntityUid reachable = default;
        await Server.WaitPost(() =>
        {
            // More windows across a gap than it can give up on, one a plan, in a few seconds. Windows do not hide each
            // other, so it sees them all, and each is nearer than the one it can get to.
            map.Grid.Comp.CanSplit = false;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 10; x < 13; x++)
            for (var y = 0; y < 9; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), Tile.Empty);

            for (var x = 13; x < 17; x++)
            for (var y = 0; y < 9; y++)
                SSpawnAtPosition(Window, At(map, x, y));

            SSpawnAtPosition(Constructor, At(map, 9, 4));
            reachable = SSpawnAtPosition(OrdinaryWall, At(map, 0, 4));
        });

        await RunUntil(Server.Timing.TickRate * 60, () => SEntMan.Deleted(reachable));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(reachable), Is.True, "It kept going back over the walls it has no way to."));
    }

    private async Task AssertConverts(EntityUid wall)
    {
        await RunUntil(Server.Timing.TickRate * 40, () => SEntMan.Deleted(wall));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(wall), Is.True, "It never turned to the wall it could convert."));
    }

    [Test]
    public async Task IdleConstructorConvertsReinforcedWallsOnceTheHiveReachesTheStage()
    {
        var map = await CreateRoom(7, 5);
        EntityUid reinforced = default;
        var stage = 0;
        TimeSpan duration = default;
        TimeSpan reinforcedDuration = default;
        await Server.WaitPost(() =>
        {
            var constructor = SSpawnAtPosition(Constructor, At(map, 3, 2));
            reinforced = SSpawnAtPosition(ReinforcedWall, At(map, 4, 2));

            var action = SProtoMan.Index(ReinforcedBuildAction);
            Assert.That(action.TryComp<WorldTargetActionComponent>(out var actionComponent, SEntMan.ComponentFactory));
            stage = ((KsFloodBuildActionEvent)actionComponent!.Event!).MinimumStage;
            var conversions = SComp<KsFloodWallConverterComponent>(constructor).Conversions;
            duration = conversions.Single(conversion => conversion.Replacement == FloodWall).Duration;
            reinforcedDuration = conversions.Single(conversion => conversion.Replacement == FloodReinforcedWall).Duration;
        });
        Assert.That(stage, Is.GreaterThan(0));
        Assert.That(reinforcedDuration, Is.GreaterThan(duration));

        int Ticks(TimeSpan time) => (int)(time.TotalSeconds * Server.Timing.TickRate);
        var slack = TimeSpan.FromSeconds(5);

        async Task SetStage(int value) => await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // Reaching the stage for real takes a carpeted station.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.Stage = value;
#pragma warning restore RA0002
        });

        await SetStage(stage - 1);
        await Server.WaitRunTicks(Ticks(reinforcedDuration + slack));
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(reinforced), Is.False, "Converted before the stage."));

        await SetStage(stage);
        // Not done in the time an ordinary wall takes.
        await Server.WaitRunTicks(Ticks(duration + slack));
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(reinforced), Is.False, "Converted too fast."));

        await RunUntil(Ticks(reinforcedDuration + slack), () => SEntMan.Deleted(reinforced));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(reinforced), Is.True, "The reinforced wall was left alone.");
            var maps = SEntMan.System<SharedMapSystem>();
            Assert.That(maps.GetAnchoredEntities(map.Grid, map.Grid.Comp, new Vector2i(4, 2))
                .Any(uid => SComp<MetaDataComponent>(uid).EntityPrototype?.ID == FloodReinforcedWall.Id), Is.True);
        });
    }

    private async Task<TestMapData> CreateRoom(int width, int height)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            // Without gravity a thrown grenade never comes to rest, and mobs drift.
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravityComponent);
        });
        return map;
    }

    private EntityCoordinates At(TestMapData map, int x, int y)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

    // Ticks the server until the condition holds, checked on the server thread between ticks.
    private async Task RunUntil(int maxTicks, Func<bool> condition)
    {
        var met = false;
        for (var tick = 0; tick < maxTicks && !met; tick++)
        {
            await Server.WaitRunTicks(1);
            await Server.WaitPost(() => met = condition());
        }
    }

    private bool IsSmashing(EntityUid uid)
        => SComp<HTNComponent>(uid).Plan?.Tasks.Any(task => task.Operator is MeleeOperator) == true;

    private void ClearWindowRoll(EntityUid uid)
        => SEntMan.System<NpcGenericCooldownSystem>().SetCooldown(uid, WindowRollCooldown.GetHashCode(), TimeSpan.Zero);

    private float Distance(EntityUid uid, EntityUid otherUid)
        => (SEntMan.System<SharedTransformSystem>().GetWorldPosition(uid) -
            SEntMan.System<SharedTransformSystem>().GetWorldPosition(otherUid)).Length();

    private float SlashDamage(EntityUid uid)
        => (float)SEntMan.System<DamageableSystem>().GetPositiveDamage((uid, SComp<DamageableComponent>(uid)))
            .DamageDict.GetValueOrDefault("Slash");

    private bool IsDamaged(EntityUid uid)
        => SEntMan.Deleted(uid) ||
           SEntMan.System<DamageableSystem>().GetPositiveDamage((uid, SComp<DamageableComponent>(uid))).GetTotal() > 0;
}
