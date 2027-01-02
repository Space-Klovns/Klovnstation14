using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;
using Content.Shared._KS14.Flood.Biomass;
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
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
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

    // Every value the Flood tests depend on is pinned here, so that balance changes leave them alone. Shared with the
    // other Flood AI fixtures.
    internal const string CombatId = "KsTestFloodAiCombat";
    internal const string OverseerId = "KsTestFloodOverseer";
    internal const string InfectorId = "KsTestFloodAiInfector";
    internal const string ConstructorId = "KsTestFloodAiConstructor";
    internal const string HumanId = "KsTestFloodHuman";
    internal const string GrowthId = "KsTestFloodAiGrowth";
    internal const string GrenadeId = "KsTestFloodGrenade";
    internal const string AxeId = "KsTestFloodAxe";
    private const string ReinforcedBuildActionId = "KsTestFloodActionReinforcedWall";

    internal const float OrderRange = 15f;
    internal const float OrderDurationSeconds = 20f;
    internal const float OrderMemorySeconds = 3f;
    internal const float OrderHoldSeconds = 10f;

    private const float OrdinaryConversionSeconds = 8f;
    private const float DoorConversionSeconds = 6f;
    private const float ReinforcedConversionSeconds = 20f;
    private const int ReinforcedStage = 2;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  parent: KsFloodCombat
  id: {CombatId}
  components:
  - type: MovementSpeedModifier
    baseWalkSpeed: 4
    baseSprintSpeed: 4
  - type: MobThresholds
    thresholds:
      0: Alive
      150: Dead
  - type: MeleeWeapon
    attackRate: 1
    range: 1.5
    damage:
      types:
        Blunt: 15
  - type: KsFloodAssignment
    radius: 8
    # Never sent off by itself.
    foraging:
      crowdLimit: 1000
      groupSize: 1
  - type: KsFloodWeaponUser
    pickupRange: 1.5
    fightRange: 5
    fightingSearchRange: 3
    ignoreDuration: 10
    refusedDuration: 60
  - type: HTN
    blackboard:
      NavPry: !type:Bool
        true
      NavInteract: !type:Bool
        true
      VisionRadius: !type:Single
        10
      AggroVisionRadius: !type:Single
        10
      MeleeRange: !type:Single
        1
      KsFloodGrenadeMaximum: !type:Single
        7
      KsFloodGrenadeRange: !type:Single
        5
      KsFloodGrenadeMinimum: !type:Single
        3
      KsFloodGrenadeClearance: !type:Single
        4

- type: entity
  parent: KsFloodOverseer
  id: {OverseerId}
  components:
  - type: KsFloodOverseer
    orderRange: {OrderRange}
    commandRange: 35
    enemySnapRange: 0.75
    orderDuration: {OrderDurationSeconds}
    orderTargetMemory: {OrderMemorySeconds}
    orderHoldDuration: {OrderHoldSeconds}
  - type: KsFloodNest
    importance: 3
    guards: 2
    alarmedGuards: 4
    postRange: 5
    recruitRange: 10
  # It acts on its own too, and may walk up to and hit whoever a test has it point at.
  - type: MovementSpeedModifier
    baseWalkSpeed: 3
    baseSprintSpeed: 3
  - type: MeleeWeapon
    attackRate: 0.5
    range: 1.5
    angle: 60
    damage:
      types:
        Blunt: 10
  - type: MobThresholds
    thresholds:
      0: Alive
      150: Dead
  # No forms or carpet of its own getting in the way.
  - type: KsFloodAbilityUser
    useInterval: 10000
  - type: KsFloodAutoBuilder
    carpetLaying:
      interval: 10000
      tiles: 1
      limit: 1
      range: 1

- type: entity
  parent: KsFloodInfector
  id: {InfectorId}
  components:
  - type: MovementSpeedModifier
    baseWalkSpeed: 6
    baseSprintSpeed: 6
  - type: KsFloodInfector
    latchRange: 1.5
  - type: KsFloodAssignment
    radius: 8
    nonHumanoidCorpsePenalty: 65
    criticalBodyPenalty: 16
    currentCorpseBonus: 4
  - type: HTN
    blackboard:
      NavPry: !type:Bool
        true
      NavInteract: !type:Bool
        true
      VisionRadius: !type:Single
        10
      AggroVisionRadius: !type:Single
        10
      MeleeRange: !type:Single
        1
      KsFloodLatchRange: !type:Single
        1.25
      KsFloodEnemyReach: !type:Single
        2.5
      KsFloodLatchWait: !type:Single
        0.5

- type: entity
  parent: KsFloodConstructor
  id: {ConstructorId}
  components:
  - type: MovementSpeedModifier
    baseWalkSpeed: 3
    baseSprintSpeed: 3
  # Only converting walls: nothing spawned or carpeted meanwhile.
  - type: KsFloodAbilityUser
    useInterval: 10000
  - type: KsFloodAutoBuilder
    carpetLaying:
      interval: 10000
      tiles: 1
      limit: 1
      range: 1
  - type: KsFloodWallConverter
    ignoreDuration: 10
    conversions:
    - whitelist:
        components:
        - ReinforcedWallReplacementMarker
      replacement: KsFloodReinforcedWall
      duration: {ReinforcedConversionSeconds}
      buildAction: {ReinforcedBuildActionId}
    - whitelist:
        components:
        - WallReplacementMarker
      replacement: KsFloodWall
      duration: {OrdinaryConversionSeconds}
    - prototypes:
      - Window
      replacement: KsFloodWindow
      duration: {OrdinaryConversionSeconds}
    - whitelist:
        components:
        - Airlock
      replacement: KsFloodDoor
      duration: {DoorConversionSeconds}
  - type: HTN
    blackboard:
      NavPry: !type:Bool
        true
      NavInteract: !type:Bool
        true
      VisionRadius: !type:Single
        10
      AggroVisionRadius: !type:Single
        10
      MeleeRange: !type:Single
        1
      InteractRange: !type:Single
        1.5

- type: entity
  parent: KsFloodActionReinforcedWall
  id: {ReinforcedBuildActionId}
  components:
  - type: WorldTargetAction
    event: !type:KsFloodBuildActionEvent
      prototype: KsFloodReinforcedWall
      minimumStage: {ReinforcedStage}

- type: entity
  parent: MobHuman
  id: {HumanId}
  components:
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Critical
      200: Dead

- type: entity
  parent: KsFloodGrowth
  id: {GrowthId}
  components:
  - type: KsFloodNest
    importance: 1
    guards: 1
    alarmedGuards: 3
    postRange: 5
    recruitRange: 10
  - type: KsFloodGrowth
    spawnInterval: 10000
    carpetLaying:
      interval: 10000
      tiles: 1
      limit: 1
      range: 1

# More hands than a form has.
- type: entity
  parent: {AxeId}
  id: KsTestFloodHeavyAxe
  components:
  - type: MultiHandedItem
    handsNeeded: 5

- type: entity
  parent: ExGrenade
  id: {GrenadeId}
  components:
  - type: TimerTrigger
    delay: 3
  - type: Explosive
    maxIntensity: 10
    intensitySlope: 3
    totalIntensity: 120

# Better than a form's bare hands.
- type: entity
  parent: FireAxe
  id: {AxeId}
  components:
  - type: MeleeWeapon
    attackRate: 1
    damage:
      types:
        Blunt: 10
        Slash: 20
";

    private readonly EntProtoId _combat = CombatId;
    private readonly EntProtoId _overseer = OverseerId;
    private readonly EntProtoId _infector = InfectorId;
    private readonly EntProtoId _constructor = ConstructorId;
    private readonly EntProtoId _human = HumanId;
    private readonly EntProtoId _growth = GrowthId;
    private readonly EntProtoId _grenade = GrenadeId;
    private readonly EntProtoId _axe = AxeId;
    private readonly EntProtoId _heavyAxe = "KsTestFloodHeavyAxe";
    private readonly ProtoId<HTNCompoundPrototype> _findWeapon = "KsFloodFindWeapon";

    private static readonly EntProtoId LiveConstructor = "KsFloodConstructor";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Pistol = "WeaponPistolMk58";
    private static readonly EntProtoId Airlock = "Airlock";
    private static readonly EntProtoId OrdinaryWall = "WallSolid";
    private static readonly EntProtoId ReinforcedWall = "WallReinforced";
    private static readonly EntProtoId FloodWall = "KsFloodWall";
    private static readonly EntProtoId FloodWindow = "KsFloodWindow";
    private static readonly EntProtoId FloodReinforcedWall = "KsFloodReinforcedWall";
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
            form = SSpawnAtPosition(_combat, At(map, 0, 1));
            window = SSpawnAtPosition(Window, At(map, 7, 1));
        });

        // Roll until the form decides to go for the window, then leave that one plan to get there.
        await RunUntil(Server.Timing.TickRate * 100, () =>
        {
            if (SComp<TransformComponent>(form).LocalPosition.X > 0.75f)
                return true;

            ClearWindowRoll(form);
            return false;
        });
        await Server.WaitAssertion(() =>
            Assert.That(SComp<TransformComponent>(form).LocalPosition.X, Is.GreaterThan(0.75f), "The form never set off."));

        await RunUntil(Server.Timing.TickRate * 10, () => IsDamaged(window));
        await Server.WaitAssertion(() =>
            Assert.That(IsDamaged(window), Is.True, "A form that set off for a window should reach it and hit it."));
    }

    [Test]
    public async Task GuardsDoNotLeaveTheirPostForWindows()
    {
        var map = await CreateRoom(12, 7);
        // The control: the same room without growth to guard, so that a roll that never succeeds can't pass this test.
        var freeMap = await CreateRoom(12, 7);
        EntityUid form = default;
        EntityUid freeForm = default;
        await Server.WaitPost(() =>
        {
            freeForm = SSpawnAtPosition(_combat, At(freeMap, 3, 3));
            SSpawnAtPosition(Window, At(freeMap, 9, 3));
            SSpawnAtPosition(_growth, At(map, 2, 3));
            form = SSpawnAtPosition(_combat, At(map, 3, 3));
            SSpawnAtPosition(Window, At(map, 9, 3));
        });
        await RunUntil(Server.Timing.TickRate * 5, () => SComp<KsFloodAssignmentComponent>(form).GuardPosition != null);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodAssignmentComponent>(form).GuardPosition, Is.Not.Null, "The form should be a guard.");
            Assert.That(SEntMan.TryGetComponent<KsFloodAssignmentComponent>(freeForm, out var assignment) &&
                        assignment.GuardPosition != null, Is.False, "The control should not be a guard.");
        });

        var left = false;
        var freeLeft = false;
        await RunUntil(Server.Timing.TickRate * 20, () =>
        {
            ClearWindowRoll(form);
            ClearWindowRoll(freeForm);
            left |= IsSmashing(form);
            freeLeft |= IsSmashing(freeForm);
            return left;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(freeLeft, Is.True, "The control never went for its window, so this test shows nothing about guards.");
            Assert.That(left, Is.False, "A guard should not abandon its post to break a window.");
        });
    }

    [Test]
    public async Task FormsGetOutOfTheirOwnGrenadeBlast()
    {
        var map = await CreateRoom(21, 21);
        EntityUid form = default;
        EntityUid grenade = default;
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(_growth, At(map, 10, 8));
            form = SSpawnAtPosition(_combat, At(map, 10, 10));
        });
        await RunUntil(Server.Timing.TickRate * 5, () => SComp<KsFloodAssignmentComponent>(form).GuardPosition != null);
        await Server.WaitAssertion(() =>
        {
            // A guard holds its post, so only the danger can move it: an idle form may wander off by chance.
            var post = SComp<KsFloodAssignmentComponent>(form).GuardPosition;
            Assert.That(post, Is.Not.Null, "The form should be a guard.");

            SEntMan.System<SharedTransformSystem>().SetCoordinates(form, post!.Value);
            grenade = SSpawnAtPosition(_grenade, post.Value);
            Assert.That(SEntMan.System<NpcGrenadeSystem>().TryThrow(form, grenade, post.Value.Offset(new Vector2(3f, 0f))), Is.True);
        });

        await RunUntil(Server.Timing.TickRate * 10, () => SEntMan.Deleted(grenade));
        await RunUntil(5, () => false);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(grenade), Is.True, "The grenade should have gone off.");
            Assert.That(IsDamaged(form), Is.False, "The thrower should have left the blast before it went off.");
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
            form = SSpawnAtPosition(_combat, At(map, 2, 2));
            var target = SSpawnAtPosition(_human, At(map, 7, 2));
            // Asleep, with a target left over from an earlier plan.
            SEntMan.System<NPCSystem>().SleepNPC(form);
            SComp<HTNComponent>(form).Blackboard.SetValue("Target", target);

            grenade = SSpawnAtPosition(_grenade, At(map, 2, 2));
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(form, grenade), Is.True);
        });

        await RunUntil(Server.Timing.TickRate * 3, () => false);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(form, grenade), Is.True,
                "A form that is not planning should not throw."));

        await Server.WaitPost(() => SEntMan.System<NPCSystem>().WakeNPC(form));
        await RunUntil(Server.Timing.TickRate * 10, () => SEntMan.Deleted(grenade) || !SEntMan.System<SharedHandsSystem>().IsHolding(form, grenade));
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
            var form = SSpawnAtPosition(_combat, At(map, 2, 2));
            human = SSpawnAtPosition(_human, At(map, 3, 2));
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(form, SSpawnAtPosition(_axe, At(map, 2, 2))), Is.True);
            var grenade = SSpawnAtPosition(_grenade, At(map, 2, 2));
            Assert.That(handsSystem.TryPickupAnyHand(form, grenade), Is.True);
            Assert.That(handsSystem.IsHolding(form, grenade, out var hand), Is.True);
            handsSystem.TrySetActiveHand(form, hand);
        });

        await RunUntil(Server.Timing.TickRate * 10, () => SlashDamage(human) > 0);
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
            form = SSpawnAtPosition(_combat, At(map, 2, 2));
            human = SSpawnAtPosition(_human, At(map, 7, 2));
            SEntMan.EnsureComponent<GodmodeComponent>(human);
            SEntMan.System<NPCSystem>().SleepNPC(SSpawnAtPosition(_combat, At(map, 8, 2)));
            grenade = SSpawnAtPosition(_grenade, At(map, 2, 2));
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(form, grenade), Is.True);
        });

        var thrown = false;
        var reached = false;
        await RunUntil(Server.Timing.TickRate * 20, () =>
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
        await Pair.RunTicksSync(Server.Timing.TickRate * 2); // a path to the pistol needs the new floor's navigation data
        EntityUid form = default;
        EntityUid pistol = default;
        EntityUid human = default;
        await Server.WaitPost(() =>
        {
            form = SSpawnAtPosition(_combat, At(map, 4, 2));
            pistol = SSpawnAtPosition(Pistol, At(map, 11, 2));

            // Asked before there is an enemy, which narrows the search.
            var upgrades = new HashSet<EntityUid>();
            SEntMan.System<KsFloodWeaponSystem>().GetUpgrades(form, 8f, upgrades);
            Assert.That(upgrades, Does.Contain(pistol), "The pistol should be an upgrade.");

            human = SSpawnAtPosition(_human, At(map, 1, 2));
            SEntMan.EnsureComponent<GodmodeComponent>(human);
        });

        var armed = false;
        var reached = false;
        await RunUntil(Server.Timing.TickRate * 20, () =>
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

#pragma warning disable RA0002 // Only read.
    [Test]
    public async Task AWeaponThatCannotBeTakenIsLeftForLonger()
    {
        var map = await CreateRoom(12, 5);
        EntityUid form = default;
        EntityUid axe = default;
        // Until the navmesh is there, it is given up on for having no way to it.
        await RunUntil(Server.Timing.TickRate * 2, () => false);
        await Server.WaitPost(() =>
        {
            axe = SSpawnAtPosition(_heavyAxe, At(map, 7, 2));
            form = SSpawnAtPosition(_combat, At(map, 2, 2));
        });

        // Ignoring it for no longer than it takes to walk away and back would have the form turn around for it for good.
        await RunUntil(Server.Timing.TickRate * 10, () => SComp<KsFloodWeaponUserComponent>(form).IgnoredWeapons.ContainsKey(axe));
        await Server.WaitAssertion(() =>
        {
            var weaponUser = SComp<KsFloodWeaponUserComponent>(form);
            Assert.That(weaponUser.IgnoredWeapons.TryGetValue(axe, out var until), Is.True, "It never tried to take the axe.");
            Assert.That(until, Is.GreaterThan(Server.Timing.CurTime + weaponUser.IgnoreDuration), "It should not come back for it soon.");
        });
    }
#pragma warning restore RA0002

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

            form = SSpawnAtPosition(_combat, At(map, 5, 2));
            SSpawnAtPosition(Pistol, At(map, 11, 2));
            axe = SSpawnAtPosition(_axe, At(map, 1, 2));
        });

        await RunUntil(Server.Timing.TickRate * 20, () => SEntMan.System<SharedHandsSystem>().IsHolding(form, axe));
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
            var form = SSpawnAtPosition(_combat, At(map, 1, 2));
            var axe = SSpawnAtPosition(_axe, At(map, 6, 2));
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
            var weaponUser = SComp<KsFloodWeaponUserComponent>(form);
            Assert.That(weaponUser.IgnoredWeapons[axe], Is.LessThanOrEqualTo(Server.Timing.CurTime + weaponUser.IgnoreDuration),
                "Its hands could take it, so it should try again soon.");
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
            builder = SSpawnAtPosition(_constructor, At(map, 2, 2));
            wall = SSpawnAtPosition(OrdinaryWall, At(map, 3, 2));
        });

        await Server.WaitRunTicks((int)(Server.Timing.TickRate * OrdinaryConversionSeconds / 2));
        await Server.WaitAssertion(() =>
        {
            var utility = SEntMan.System<NPCUtilitySystem>();
            var other = SSpawnAtPosition(_constructor, At(map, 4, 2));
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
            body = SSpawnAtPosition(_human, At(map, 8, 2));
            SEntMan.System<DamageableSystem>().SetDamage(body, new DamageSpecifier { DamageDict = { ["Blunt"] = blunt } });
        });

        // Long enough for its physics body to fall asleep.
        await Pair.RunTicksSync(Server.Timing.TickRate * 5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<MobStateComponent>(body).CurrentState, Is.EqualTo(state));
            infector = SSpawnAtPosition(_infector, At(map, 2, 2));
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
            infector = SSpawnAtPosition(_infector, At(map, 2, 2));
            var corpse = SSpawnAtPosition(_human, At(map, 8, 2));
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
            // Beside its way there: it runs on until it next plans, and must still have the enemy in reach by then.
            enemy = SSpawnAtPosition(_human, SComp<TransformComponent>(infector).Coordinates.Offset(new Vector2(2f, 1f)));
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
            SSpawnAtPosition(_constructor, At(map, 2, 2));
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
            Assert.That(SEntMan.System<KsFloodWallConversionSystem>().TryGetConversion(SSpawnAtPosition(LiveConstructor, At(map, 1, 2)),
                    SSpawnAtPosition(prototype, At(map, 3, 2)), out _),
                Is.EqualTo(convertible)));
    }

    [Test]
    public async Task IdleConstructorConvertsAnOrdinaryWallOverTime()
    {
        var map = await CreateRoom(7, 5);
        EntityUid normal = default;
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(_constructor, At(map, 3, 2));
            normal = SSpawnAtPosition(OrdinaryWall, At(map, 4, 2));
        });

        await Server.WaitRunTicks((int)(Server.Timing.TickRate * OrdinaryConversionSeconds / 2));
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(normal), Is.False, "Converted too fast."));

        await RunUntil((int)(Server.Timing.TickRate * OrdinaryConversionSeconds * 2), () => SEntMan.Deleted(normal));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(normal), Is.True, "Ordinary wall should be converted after uninterrupted work.");
            var maps = SEntMan.System<SharedMapSystem>();
            Assert.That(maps.GetAnchoredEntities(map.Grid, map.Grid.Comp, new Vector2i(4, 2))
                .Any(uid => SComp<MetaDataComponent>(uid).EntityPrototype?.ID == FloodWall.Id), Is.True);
        });
    }

    // A body never leaves a door by itself, so waiting for it would be the last thing the constructor does.
    [Test]
    public async Task ConstructorDoesNotWaitForABodyInADoor()
    {
        var map = await CreateRoom(9, 5);
        EntityUid door = default;
        EntityUid wall = default;
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(_constructor, At(map, 3, 2));
            door = SSpawnAtPosition(Airlock, At(map, 4, 2));
            // A shut one would push the body out.
            SEntMan.System<SharedDoorSystem>().StartOpening(door);
            wall = SSpawnAtPosition(OrdinaryWall, At(map, 0, 2));
        });

        // Once the work has begun, so that only its patience can run out.
        await RunUntil(Server.Timing.TickRate * 5, () => SEntMan.HasComponent<KsFloodWallClaimComponent>(door) &&
                                                         SComp<DoorComponent>(door).State == DoorState.Open);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodWallClaimComponent>(door), "It never started on the door.");
            var corpse = SSpawnAtPosition(_human, At(map, 4, 2));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
        });
        await AssertConverts(wall);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(door), "The body was shut into the door."));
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

            var constructor = SSpawnAtPosition(_constructor, At(map, 6, 2));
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
            SSpawnAtPosition(_constructor, At(map, 4, 2));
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

            constructor = SSpawnAtPosition(_constructor, At(map, 6, 2));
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

            SSpawnAtPosition(_constructor, At(map, 9, 4));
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
        await Server.WaitPost(() =>
        {
            SSpawnAtPosition(_constructor, At(map, 3, 2));
            reinforced = SSpawnAtPosition(ReinforcedWall, At(map, 4, 2));
        });

        var duration = TimeSpan.FromSeconds(OrdinaryConversionSeconds);
        var reinforcedDuration = TimeSpan.FromSeconds(ReinforcedConversionSeconds);

        int Ticks(TimeSpan time) => (int)(time.TotalSeconds * Server.Timing.TickRate);
        var slack = TimeSpan.FromSeconds(5);

        async Task SetStage(int value) => await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // Reaching the stage for real takes a carpeted station.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.Stage = value;
#pragma warning restore RA0002
        });

        await SetStage(ReinforcedStage - 1);
        await Server.WaitRunTicks(Ticks(reinforcedDuration + slack));
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(reinforced), Is.False, "Converted before the stage."));

        await SetStage(ReinforcedStage);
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
