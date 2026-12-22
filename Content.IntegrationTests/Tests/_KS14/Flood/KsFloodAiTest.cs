using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.Gravity;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Melee;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodCoordinationSystem))]
public sealed class KsFloodAiTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Grenade = "ExGrenade";
    private static readonly EntProtoId Human = "MobHuman";

    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId OrdinaryWall = "WallSolid";
    private static readonly EntProtoId ReinforcedWall = "WallReinforced";
    private static readonly EntProtoId FloodWall = "KsFloodWall";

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

    private bool IsDamaged(EntityUid uid)
        => SEntMan.Deleted(uid) ||
           SEntMan.System<DamageableSystem>().GetPositiveDamage((uid, SComp<DamageableComponent>(uid))).GetTotal() > 0;
}
