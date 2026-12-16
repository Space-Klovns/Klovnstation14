#nullable enable
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Recovery;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Shared._KS14.NPC;
using Content.Shared.Damage.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What the tests of an always-solo raid NPC (<see cref="KsNpcSoloSystem"/>) share: a godmode hostile to put in front of it,
///         turning it to face, waiting until it has reacted, an open grid, and reading its live plan every tick into a
///         <see cref="PlanLog"/> (plans may be over in a tick: it is already where it should be).
/// </summary>
public abstract class KsRaidSoloTestBase : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    protected static readonly EntProtoId WallPrototype = "WallSolid";

    /// <summary>What the NPC under test is spawned from.</summary>
    protected abstract EntProtoId MobPrototype { get; }

    /// <summary>What it is hostile to.</summary>
    protected abstract EntProtoId HostilePrototype { get; }

    /// <summary>A prototype of the module that is there only if the module is, to skip the test without it.</summary>
    protected abstract ProtoId<HTNCompoundPrototype> ModuleRoot { get; }

    /// <summary>
    ///     What an NPC's plans have done so far.
    /// </summary>
    protected sealed class PlanLog
    {
        /// <summary>It looked for cover with a shot (the plan may be over in a tick: it is already where it should be).</summary>
        public bool TookCover;
        public bool FellBack;
        public bool UnlitWatch;
        public bool ClosedIn;
        public bool Searched;
        public bool Watched;
        public readonly StringBuilder Text = new();
        public string Last = string.Empty;
    }

    /// <summary>
    ///     Whether <paramref name="plan"/> is the one that watches from cover for a hostile it has no lit target of; none by default.
    /// </summary>
    protected virtual bool IsUnlitWatchPlan(HTNPlan plan)
    {
        return false;
    }

    protected void IgnoreWithoutModule()
    {
        if (!Server.ProtoMan.HasIndex(ModuleRoot))
            Assert.Ignore("the raid NPCs are in the private _KsModule submodule, which is not present");
    }

    protected EntityUid SpawnHostile(EntityUid gridUid, float x, float y)
    {
        var hostileUid = Server.EntMan.SpawnAttachedTo(HostilePrototype, new EntityCoordinates(gridUid, new Vector2(x, y)));
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);
        return hostileUid;
    }

    protected EntityUid SpawnMob(EntityUid gridUid, float x, float y)
    {
        var mobUid = SpawnMobUngodded(gridUid, x, y);
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(mobUid);
        return mobUid;
    }

    /// <summary>
    ///     Spawns the NPC under test; a humanoid spawner's mob is made by the humanoid system, so that is for the subclass.
    /// </summary>
    protected virtual EntityUid SpawnMobUngodded(EntityUid gridUid, float x, float y)
    {
        return Server.EntMan.SpawnAttachedTo(MobPrototype, new EntityCoordinates(gridUid, new Vector2(x, y)));
    }

    /// <summary>
    ///     Turns <paramref name="viewerUid"/> to face <paramref name="targetUid"/>: it sees only what is in front of it, and
    ///         which way a spawned mob faces is luck.
    /// </summary>
    protected void Face(EntityUid viewerUid, EntityUid targetUid)
    {
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        var offset = transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(viewerUid);
        transformSystem.SetWorldRotation(viewerUid, offset.ToWorldAngle());
    }

    /// <summary>
    ///     Waits until <paramref name="viewerUid"/> has seen and reacted to <paramref name="targetUid"/>, which a lost contact has
    ///         to have been (up to a generous cap).
    /// </summary>
    protected async Task WaitForReaction(EntityUid viewerUid, EntityUid targetUid)
    {
        var reacted = false;
        for (var tick = 0; tick < 600 && !reacted; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
                reacted = Server.EntMan.System<NpcPerceptionSystem>().TryGetContact(viewerUid, targetUid, out var contact) &&
                    contact is { State: NpcContactState.Visible, Reacted: true });
        }

        Assert.That(reacted, "the NPC should have seen and reacted to the hostile");
    }

    protected async Task<EntityUid> MakeOpenGrid(Vector2i min, Vector2i max)
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(Server.EntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, min, max).Owner;
            GiveGravity(Server.EntMan, gridUid);
        });
        return gridUid;
    }

    /// <summary>
    ///     Runs <paramref name="ticks"/> ticks, reading the NPCs' plans after each.
    /// </summary>
    protected async Task Sample(int ticks, params (EntityUid Uid, PlanLog Log)[] mobs)
    {
        for (var tick = 0; tick < ticks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                foreach (var (uid, log) in mobs)
                    Record(uid, log, tick);
            });
        }
    }

    private void Record(EntityUid uid, PlanLog log, int tick)
    {
        var fairnessComponent = Server.EntMan.GetComponent<KsNpcFairnessComponent>(uid);
        log.TookCover |= fairnessComponent.SoloCoverReadyAt > TimeSpan.Zero;
        log.FellBack |= fairnessComponent.SoloFallBackReadyAt > TimeSpan.Zero;
        log.Watched |= fairnessComponent.SoloAmbushReadyAt > TimeSpan.Zero && Server.EntMan.HasComponent<NpcRecoveringComponent>(uid);

        if (Server.EntMan.GetComponent<HTNComponent>(uid).Plan is not { } plan)
            return;

        foreach (var task in plan.Tasks)
        {
            switch (task.Operator)
            {
                case MoveToOperator { TargetKey: "TargetCoordinates", LineOfFire: true }:
                    log.ClosedIn = true;
                    break;
                case MoveToOperator { TargetKey: var key } when key.EndsWith("SearchCoordinates"):
                    log.Searched = true;
                    break;
            }
        }

        log.UnlitWatch |= IsUnlitWatchPlan(plan);

        var contacts = string.Join(";", Server.EntMan.GetComponent<NpcPerceptionComponent>(uid).Contacts.Select(contact => contact.Value.State));
        var record = $"{contacts} {string.Join(",", plan.BranchTraversalRecord)} " +
            string.Join(">", plan.Tasks.Select(task => task.Operator.GetType().Name.Replace("Operator", string.Empty)));
        if (record != log.Last)
            log.Text.AppendLine($"+{tick}: {record}");

        log.Last = record;
    }
}
