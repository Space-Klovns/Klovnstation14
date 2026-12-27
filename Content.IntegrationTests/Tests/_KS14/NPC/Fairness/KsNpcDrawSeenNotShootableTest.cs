#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Damage.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     A raid regular that sees a hostile it cannot shoot, through a row of windows, does something about it: goes round to
///         a shot, whether or not it has a draw (<see cref="KsNpcDrawSystem"/>) and however the hostile got there.
/// </summary>
public sealed class KsNpcDrawSeenNotShootableTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private readonly ProtoId<HTNCompoundPrototype> _operativeRoot = "KsOperativeCombatCompound";

    // Not static: the YAML linter validates every static id, and this one is in the private submodule.
    private readonly EntProtoId _raidRegularPistol = "KsRaidSpawnerOperativeNtArmedPistol";

    private readonly EntProtoId _drawOnly = "KsDrawSeenTestDrawOnly";

    // A long draw, so a hostile can be moved mid-draw on any machine, and no aim error.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDrawSeenTestDrawOnly
  categories: [ HideSpawnMenu ]
  components:
  - type: KsNpcFairness
    draw:
      time: 1.5
      forgetTime: 3
      alertMarker: OpInCombat
";

    public enum Fairness
    {
        /// <summary>Without <see cref="KsNpcFairnessComponent"/>.</summary>
        None,
        /// <summary>As the raid regular is spawned: a draw and aim error.</summary>
        AsSpawned,
        /// <summary>The test's long draw, and no aim error.</summary>
        DrawOnly,
    }

    public enum Approach
    {
        /// <summary>Behind the glass from the start.</summary>
        FromStart,
        /// <summary>In the open, then behind the glass while the regular is still drawing on it.</summary>
        MidDraw,
        /// <summary>In the open, then behind the glass a second after the regular could first fire.</summary>
        AfterDraw,
    }

    private const int WindowColumn = 8;

    // The open spot is seen and shot past the end of the windows; the glass spot only through them.
    private static readonly Vector2i OpenSpot = new(9, 8);
    private static readonly Vector2i GlassSpot = new(11, 2);

    /// <summary>
    ///     The spot behind the windows nearest <paramref name="hunterPosition"/>, on the grid, that
    ///         it sees through the glass alone, if there is one within <paramref name="sight"/>. Fighting in the open, a
    ///         regular backs off to its preferred range and may end up too far from all of them to notice anything there:
    ///         the premise below, seen and not shootable, would then fail on where the fight left it rather than on
    ///         anything under test.
    /// </summary>
    private static bool TryGetGlassSpotFacing(Vector2 hunterPosition, float sight, out Vector2i best)
    {
        const float windowBottom = -2f;
        const float windowTop = 5f - 0.4f; // the top window's upper edge, less a body's width: the line passes no closer

        best = default;
        var bestDistance = sight;
        if (hunterPosition.X >= WindowColumn)
            return false;

        var found = false;

        for (var x = WindowColumn + 1; x <= WindowColumn + 4; x++)
        {
            for (var y = -2; y <= 3; y++)
            {
                var spot = new Vector2(x + 0.5f, y + 0.5f);
                var throughGlass = true;
                foreach (var columnEdge in new[] { (float) WindowColumn, WindowColumn + 1f })
                {
                    var along = (columnEdge - hunterPosition.X) / (spot.X - hunterPosition.X);
                    var crossing = hunterPosition.Y + (spot.Y - hunterPosition.Y) * along;
                    throughGlass &= crossing is >= windowBottom and <= windowTop;
                }

                var distance = (spot - hunterPosition).Length();
                if (!throughGlass || distance >= bestDistance)
                    continue;

                best = new Vector2i(x, y);
                bestDistance = distance;
                found = true;
            }
        }

        return found;
    }

    [Test]
    [Combinatorial]
    public async Task TestSeenNotShootableActs(
        [Values] Fairness fairness,
        [Values] Approach approach,
        [Values(1, 2)] int squadSize)
    {
        if (!Server.ProtoMan.HasIndex(_operativeRoot))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        const int maxActTicks = 1800;
        const int maxOpenTicks = 1800; // well past any draw: it may have to come back within sight of the glass first

        var entManager = Server.EntMan;
        var timing = Server.ResolveDependency<IGameTiming>();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var lineOfFireSystem = entManager.System<NpcLineOfFireSystem>();
        var perceptionSystem = entManager.System<NpcPerceptionSystem>();
        var godmodeSystem = entManager.System<SharedGodmodeSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, targetUid = default;
        var hunters = new List<EntityUid>();

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(0, -2), new Vector2i(22, 14)).Owner;
            GiveGravity(entManager, gridUid);

            // Windows from the bottom edge to y 4, open above; a wall behind the hostile.
            for (var y = -2; y <= 14; y++)
            {
                if (y <= 4)
                    SpawnAt(entManager, TestWindow, gridUid, WindowColumn, y);

                SpawnAt(entManager, TestWall, gridUid, 21, y);
            }

            var start = approach == Approach.FromStart ? GlassSpot : OpenSpot;
            targetUid = SpawnAt(entManager, SyndicateMob, gridUid, start.X, start.Y);
            godmodeSystem.EnableGodmode(targetUid);

            for (var i = 0; i < squadSize; i++)
            {
                SpawnAt(entManager, _raidRegularPistol, gridUid, 5, 3 - i * 2);
            }
        });

        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, HTNComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out _, out var transformComponent))
            {
                if (transformComponent.MapID == map.MapId && uid != targetUid)
                    hunters.Add(uid);
            }

            Assert.That(hunters, Has.Count.EqualTo(squadSize), "the spawners should have made the regulars");

            foreach (var hunterUid in hunters)
            {
                godmodeSystem.EnableGodmode(hunterUid);

                switch (fairness)
                {
                    case Fairness.None:
                        entManager.RemoveComponent<KsNpcFairnessComponent>(hunterUid);
                        break;
                    case Fairness.DrawOnly:
                        entManager.AddComponents(hunterUid, Server.ProtoMan.Index(_drawOnly));
                        break;
                }

                Assert.That(entManager.HasComponent<KsNpcFairnessComponent>(hunterUid), Is.EqualTo(fairness != Fairness.None));
            }
        });

        var log = new StringBuilder();

        void Log(string label)
        {
            foreach (var hunterUid in hunters)
            {
                var htnComponent = entManager.GetComponent<HTNComponent>(hunterUid);
                var branches = htnComponent.Plan == null ? "no plan" : string.Join(",", htnComponent.Plan.BranchTraversalRecord);
                var ranged = entManager.TryGetComponent<NPCRangedCombatComponent>(hunterUid, out var rangedComponent)
                    ? $"{rangedComponent.Status} los {rangedComponent.TargetInLOS}"
                    : "no ranged";
                var draw = entManager.TryGetComponent<KsNpcFairnessComponent>(hunterUid, out var fairnessComponent)
                    ? $"draw ready {(fairnessComponent.DrawReadyAt - timing.CurTime).TotalSeconds:0.00}s"
                    : "no draw";
                log.AppendLine($"{label} {hunterUid}: at {transformSystem.GetMapCoordinates(hunterUid).Position}, branches {branches}, " +
                    $"operator {htnComponent.Plan?.CurrentOperator.GetType().Name}, {ranged}, {draw}");
            }
        }

        // The hostile in the open until the moment the approach calls for, then behind the glass.
        if (approach != Approach.FromStart)
        {
            TimeSpan? readyAt = null;
            var moved = false;

            for (var tick = 0; tick < maxOpenTicks && !moved; tick++)
            {
                await Pair.RunTicksSync(1);
                await Server.WaitPost(() =>
                {
                    var hunterUid = hunters[0];
                    var drawing = false;
                    var inLos = entManager.TryGetComponent<NPCRangedCombatComponent>(hunterUid, out var rangedComponent) &&
                        rangedComponent.TargetInLOS;

                    if (entManager.TryGetComponent<KsNpcFairnessComponent>(hunterUid, out var fairnessComponent))
                    {
                        drawing = fairnessComponent.DrawTarget == targetUid && timing.CurTime < fairnessComponent.DrawReadyAt;
                        if (fairnessComponent.DrawTarget == targetUid)
                            readyAt ??= fairnessComponent.DrawReadyAt;
                    }
                    else if (inLos)
                    {
                        readyAt ??= timing.CurTime;
                    }

                    var step = approach == Approach.MidDraw
                        ? fairness == Fairness.None ? inLos : drawing
                        : readyAt is { } ready && timing.CurTime >= ready + TimeSpan.FromSeconds(1);

                    if (tick % 60 == 0)
                        Log($"open +{tick}");

                    // How far it notices what it is not already fighting, the shorter of its two ranges.
                    var sight = entManager.GetComponent<HTNComponent>(hunterUid).Blackboard.GetValueOrDefault<float>("VisionRadius", entManager);
                    var hunterPosition = transformSystem.ToCoordinates(gridUid, transformSystem.GetMapCoordinates(hunterUid)).Position;
                    if (!step || !TryGetGlassSpotFacing(hunterPosition, sight, out var glassSpot))
                        return;

                    Log($"step +{tick}");
                    transformSystem.SetCoordinates(targetUid,
                        new EntityCoordinates(gridUid, new Vector2(glassSpot.X + 0.5f, glassSpot.Y + 0.5f)));
                    moved = true;
                });
            }

            Assert.That(moved, $"the regular should have drawn on the hostile in the open, within sight of a spot behind the glass:\n{log}");
        }

        // The premise: seen through the glass, with no shot.
        var seen = false;
        for (var tick = 0; tick < 300 && !seen; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() => seen = hunters.Any(hunterUid => perceptionSystem.IsVisible(hunterUid, targetUid)));
        }

        var startPositions = new Dictionary<EntityUid, Vector2>();
        await Server.WaitAssertion(() =>
        {
            Log("behind glass");
            Assert.That(seen, $"it should see the hostile through the windows:\n{log}");

            foreach (var hunterUid in hunters)
            {
                startPositions[hunterUid] = transformSystem.GetMapCoordinates(hunterUid).Position;
            }
        });

        var acted = new HashSet<EntityUid>();
        for (var tick = 0; tick < maxActTicks && acted.Count < hunters.Count; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                foreach (var hunterUid in hunters)
                {
                    var moved = (transformSystem.GetMapCoordinates(hunterUid).Position - startPositions[hunterUid]).Length() > 1.5f;
                    if (moved || lineOfFireSystem.HasLineOfFire(hunterUid, targetUid, range: 64f))
                        acted.Add(hunterUid);
                }

                if (tick % 60 == 0)
                    Log($"+{tick}");
            });
        }

        Assert.That(acted, Has.Count.EqualTo(hunters.Count),
            $"every regular should go for a shot at the hostile it sees through the glass, not stand there:\n{log}");
    }
}
