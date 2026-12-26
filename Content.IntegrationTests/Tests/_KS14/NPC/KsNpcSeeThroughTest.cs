#nullable enable
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A hostile seen through something an NPC cannot walk through - glass, a railing, a field - is no nearer for being
///         seen: the NPC goes round to it rather than straight at it, and stands at the glass no longer.
/// </summary>
public sealed class KsNpcSeeThroughTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private const string TargetKey = "Target";

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";

    // Not static: the YAML linter validates every static id, and this one is in the private submodule.
    private readonly EntProtoId _raidRegularPistol = "KsRaidSpawnerOperativeNtArmedPistol";

    /// <summary>
    ///     <see cref="ClearWalkPrecondition"/>: met over open floor, not with a window or a table in between, though the
    ///         window hides nothing.
    /// </summary>
    [TestCase(null, true)]
    [TestCase(TestWindow, false)]
    [TestCase(TestTable, false)]
    public async Task TestClearWalkPrecondition(string? obstacle, bool met)
    {
        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid ownerUid = default, targetUid = default;

        await Server.WaitPost(() =>
        {
            var gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-2, -2), new Vector2i(8, 2)).Owner;
            ownerUid = SpawnAt(entManager, SyndicateMob, gridUid, 0, 0);
            targetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 5, 0);

            if (obstacle != null)
                SpawnAt(entManager, obstacle, gridUid, 2, 0);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, ownerUid);
            blackboard.SetValue(TargetKey, targetUid);

            var precondition = new ClearWalkPrecondition { TargetKey = TargetKey };
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(precondition, oneOff: true);
            var inverted = new ClearWalkPrecondition { TargetKey = TargetKey, Invert = true };
            entManager.EntitySysManager.DependencyCollection.InjectDependencies(inverted, oneOff: true);

            Assert.Multiple(() =>
            {
                Assert.That(precondition.IsMet(blackboard), Is.EqualTo(met), obstacle ?? "open floor");
                Assert.That(inverted.IsMet(blackboard), Is.EqualTo(!met), "inverted");
            });
        });
    }

    /// <summary>
    ///     A raid regular that sticks to cover, with a pistol that does not reach, sees a hostile through a row of windows
    ///         and has no shot through them. It used to bound for the wall nearest the hostile, which is the glass, and
    ///         stand there for as long as it could see it; now it goes round, through the gap further along, and gets a shot.
    /// </summary>
    [Test]
    public async Task TestCoverOnlyRegularGoesRoundGlass()
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        const int maxTicks = 1800;
        const int windowColumn = 8;

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var lineOfFireSystem = entManager.System<NpcLineOfFireSystem>();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var orderSystem = entManager.System<NpcSquadOrderSystem>();
        var godmodeSystem = entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, targetUid = default, hunterUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(0, -2), new Vector2i(22, 14)).Owner;
            GiveGravity(entManager, gridUid);

            // A row of windows between the two of them, and a gap well along it; a wall behind the hostile.
            for (var y = -2; y <= 14; y++)
            {
                if (y != 10)
                    SpawnAt(entManager, y < 10 ? TestWindow : TestWall, gridUid, windowColumn, y);

                SpawnAt(entManager, TestWall, gridUid, 21, y);
            }

            // Close enough that the regular sees the hostile through the glass whatever its sight range is tuned to.
            SpawnAt(entManager, _raidRegularPistol, gridUid, 5, 4);
            targetUid = SpawnAt(entManager, SyndicateMob, gridUid, 11, 4);
            godmodeSystem.EnableGodmode(targetUid);
        });

        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, HTNComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out _, out var transformComponent))
            {
                if (transformComponent.MapID == map.MapId && uid != targetUid)
                    hunterUid = uid;
            }

            Assert.That(hunterUid.IsValid(), "the spawner should have made the regular");
            godmodeSystem.EnableGodmode(hunterUid);
        });

        // The premise: it sees the hostile through the glass, and has no shot.
        var log = new StringBuilder();
        var seen = false;
        for (var tick = 0; tick < 300 && !seen; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
            {
                seen = perceptionSystem.IsVisible(hunterUid, targetUid);
                var state = perceptionSystem.TryGetContact(hunterUid, targetUid, out var contact) ? contact.State.ToString() : "none";
                log.AppendLine($"premise +{tick}: at {transformSystem.GetMapCoordinates(hunterUid).Position}, contact {state}");
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(seen, $"it should see the hostile through the windows:\n{log}");
            Assert.That(transformSystem.GetMapCoordinates(hunterUid).Position.X, Is.LessThan(windowColumn), $"it starts on its own side:\n{log}");
            Assert.That(lineOfFireSystem.HasLineOfFire(hunterUid, targetUid, range: 64f), Is.False, "with no shot through the glass");
        });

        var through = false;
        for (var tick = 0; tick < maxTicks && !through; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                var position = transformSystem.GetMapCoordinates(hunterUid).Position;
                through = position.X > windowColumn + 0.5f || lineOfFireSystem.HasLineOfFire(hunterUid, targetUid, range: 64f);

                if (tick % 60 != 0)
                    return;

                var htnComponent = entManager.GetComponent<HTNComponent>(hunterUid);
                var branches = htnComponent.Plan == null ? "no plan" : string.Join(",", htnComponent.Plan.BranchTraversalRecord);
                var order = orderSystem.TryGetOrder(hunterUid, out var npcOrder) ? npcOrder.Kind.ToString() : "none";
                log.AppendLine($"+{tick}: at {position}, branches {branches}, operator {htnComponent.Plan?.CurrentOperator.GetType().Name}, order {order}");
            });
        }

        Assert.That(through, $"it should go round the glass to the hostile, not stand at it:\n{log}");
    }
}
