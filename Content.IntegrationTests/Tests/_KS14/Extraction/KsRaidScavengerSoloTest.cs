#nullable enable
using System.Linq;
using System.Numerics;
using System.Text;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.Fairness;
using Content.Shared._KS14.CCVar;
using Content.Server._KS14.NPC.Recovery;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Shared.Damage.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The raid scavenger always on its own plays defensive (<see cref="KsNpcSoloSystem"/>, the module's solo settings and
///         <c>KsSoloDefenseCompound</c>): with a hostile in sight it holds a spot with a line of fire and gives ground when the
///         hostile closes; with the hostile lost it checks the last-seen spot only if that is near, and otherwise watches the way in.
///         One in company (an ally within its company range) does as scavengers always did. What the plans do is read off the
///         live plan, sampled every few ticks.
/// </summary>
public sealed class KsRaidScavengerSoloTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    private static readonly EntProtoId WallPrototype = "WallSolid";
    private static readonly ProtoId<Content.Shared.Damage.Prototypes.DamageTypePrototype> BluntDamage = "Blunt";

    /// <summary>
    ///     What a scavenger's plans have done so far.
    /// </summary>
    private sealed class PlanLog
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

    private void IgnoreWithoutModule()
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");
    }

    private EntityUid SpawnHostile(EntityUid gridUid, float x, float y)
    {
        var hostileUid = Server.EntMan.SpawnAttachedTo(NanoTrasenMob, new EntityCoordinates(gridUid, new Vector2(x, y)));
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);
        return hostileUid;
    }

    private EntityUid SpawnScavenger(EntityUid gridUid, float x, float y)
    {
        var scavengerUid = Server.EntMan.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(x, y)));
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(scavengerUid);
        return scavengerUid;
    }

    /// <summary>
    ///     Turns <paramref name="viewerUid"/> to face <paramref name="targetUid"/>: it sees only what is in front of it, and
    ///         which way a spawned mob faces is luck.
    /// </summary>
    private void Face(EntityUid viewerUid, EntityUid targetUid)
    {
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        var offset = transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(viewerUid);
        transformSystem.SetWorldRotation(viewerUid, offset.ToWorldAngle());
    }

    /// <summary>
    ///     Waits until <paramref name="viewerUid"/> has seen and reacted to <paramref name="targetUid"/>, which a lost contact has
    ///         to have been (up to a generous cap).
    /// </summary>
    private async Task WaitForReaction(EntityUid viewerUid, EntityUid targetUid)
    {
        var reacted = false;
        for (var tick = 0; tick < 600 && !reacted; tick += 5)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() =>
                reacted = Server.EntMan.System<Content.Server._KS14.NPC.Perception.NpcPerceptionSystem>().TryGetContact(viewerUid, targetUid, out var contact) &&
                    contact is { State: Content.Shared._KS14.NPC.NpcContactState.Visible, Reacted: true });
        }

        Assert.That(reacted, "the scavenger should have seen and reacted to the hostile");
    }

    private async Task<EntityUid> MakeOpenGrid(Vector2i min, Vector2i max)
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
    ///     Runs <paramref name="ticks"/> ticks, reading the scavengers' plans every few.
    /// </summary>
    private async Task Sample(int ticks, params (EntityUid Uid, PlanLog Log)[] scavengers)
    {
        for (var tick = 0; tick < ticks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                foreach (var (uid, log) in scavengers)
                {
                    if (Server.EntMan.GetComponent<HTNComponent>(uid).Plan is not { } plan)
                        continue;

                    foreach (var task in plan.Tasks)
                    {
                        switch (task.Operator)
                        {
                            case MoveToOperator { TargetKey: "TargetCoordinates", LineOfFire: true }:
                                log.ClosedIn = true;
                                break;
                            case MoveToOperator { TargetKey: "ScavSearchCoordinates" }:
                                log.Searched = true;
                                break;
                        }
                    }

                    log.UnlitWatch |= plan.BranchTraversalRecord.FirstOrDefault() == 3; // KsRaidSoloWatchCompound
                    var fairnessComponent = Server.EntMan.GetComponent<KsNpcFairnessComponent>(uid);
                    log.TookCover |= fairnessComponent.SoloCoverReadyAt > TimeSpan.Zero;
                    log.FellBack |= fairnessComponent.SoloFallBackReadyAt > TimeSpan.Zero;
                    log.Watched |= fairnessComponent.SoloAmbushReadyAt > TimeSpan.Zero && Server.EntMan.HasComponent<NpcRecoveringComponent>(uid);
                    var contacts = string.Join(";", Server.EntMan.GetComponent<Content.Server._KS14.NPC.Perception.NpcPerceptionComponent>(uid).Contacts
                        .Select(contact => contact.Value.State));
                    var soloSystem = Server.EntMan.System<KsNpcSoloSystem>();
                    var record = $"solo {Server.EntMan.System<KsNpcLoneSurvivorSystem>().IsSolo(uid)} cover {soloSystem.IsDue(uid, KsNpcSoloAction.Cover)} fb {soloSystem.IsDue(uid, KsNpcSoloAction.FallBack)} " + contacts + " " + string.Join(",", plan.BranchTraversalRecord) + " " +
                        string.Join(">", plan.Tasks.Select(task => task.Operator.GetType().Name.Replace("Operator", "")));
                    if (record != log.Last)
                        log.Text.AppendLine($"+{tick}: {record}");
                    log.Last = record;
                }
            });
        }
    }

    /// <summary>
    ///     A hostile in sight far off: one always on its own does not walk up to it (it takes cover that keeps a shot, or holds
    ///         where it has one); one with an ally near does.
    /// </summary>
    [Test]
    public async Task TestSoloScavengerDoesNotCloseIn()
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -40), new Vector2i(40, 8));
        EntityUid soloUid = default, companyUid = default, soloHostileUid = default, companyHostileUid = default;
        await Server.WaitPost(() =>
        {
            foreach (var rowY in new[] { 0f, -30f })
            {
                // A wall column ending beside the scavenger: a corner to take cover at.
                for (var y = 1; y <= 7; y++)
                    Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(9.5f, rowY + y + 0.5f)));

                var hostileUid = SpawnHostile(gridUid, 0.5f, rowY + 0.5f);
                if (rowY == 0f)
                    soloHostileUid = hostileUid;
                else
                    companyHostileUid = hostileUid;
            }

            soloUid = SpawnScavenger(gridUid, 7.5f, 0.5f);
            companyUid = SpawnScavenger(gridUid, 7.5f, -29.5f);
            SpawnScavenger(gridUid, 7.5f, -27.5f); // its company
            Face(soloUid, soloHostileUid);
            Face(companyUid, companyHostileUid);
        });

        var soloLog = new PlanLog();
        var companyLog = new PlanLog();
        await Sample(240, (soloUid, soloLog), (companyUid, companyLog));

        Assert.Multiple(() =>
        {
            Assert.That(soloLog.ClosedIn, Is.False, $"one on its own should not walk up to the hostile\n{soloLog.Text}");
            Assert.That(soloLog.TookCover, Is.True, $"it should have taken cover with a shot\n{soloLog.Text}\nCOMPANY\n{companyLog.Text}");
            Assert.That(companyLog.ClosedIn, Is.True, $"control: one in company closes in\n{companyLog.Text}");
            Assert.That(companyLog.TookCover, Is.False, $"control: one in company takes no solo cover\n{companyLog.Text}");
        });
    }

    /// <summary>
    ///     A hostile in sight that closes inside the fall-back range: a solo scavenger gives ground to a spot no nearer than it.
    /// </summary>
    [Test]
    public async Task TestSoloScavengerFallsBackWhenPressed()
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid scavengerUid = default, hostileUid = default;
        float fallBackRange = 0f;
        await Server.WaitPost(() =>
        {
            Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(8.5f, 2.5f)));
            Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(8.5f, -1.5f)));
            Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(4.5f, 2.5f)));
            Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(4.5f, -1.5f)));
            scavengerUid = SpawnScavenger(gridUid, 8.5f, 0.5f);
            fallBackRange = Server.EntMan.GetComponent<KsNpcFairnessComponent>(scavengerUid).Solo!.FallBackRange;
            hostileUid = SpawnHostile(gridUid, 0.5f, 0.5f);
            Face(scavengerUid, hostileUid);
        });

        await WaitForReaction(scavengerUid, hostileUid);

        // The hostile walks up to it, within the range it presses at.
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        var pressedLog = new PlanLog();
        var distanceAfter = 0f;
        await Server.WaitPost(() =>
        {
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid,
                transformSystem.GetWorldPosition(scavengerUid) - new Vector2(fallBackRange - 1f, 0f)));
            Face(scavengerUid, hostileUid);
        });
        // Held there for a few seconds (the scavenger's own backing off would otherwise end the pressing at once).
        for (var step = 0; step < 6 && !pressedLog.FellBack; step++)
        {
            await Server.WaitPost(() =>
            {
                transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid,
                    transformSystem.GetWorldPosition(scavengerUid) - new Vector2(fallBackRange - 1f, 0f)));
                Face(scavengerUid, hostileUid);
            });
            await Sample(15, (scavengerUid, pressedLog));
        }

        await Pair.RunTicksSync(60);
        await Server.WaitPost(() => distanceAfter = (transformSystem.GetWorldPosition(scavengerUid) - transformSystem.GetWorldPosition(hostileUid)).Length());

        Assert.Multiple(() =>
        {
            Assert.That(pressedLog.FellBack, Is.True, $"pressed, it should look for cover further off\n{pressedLog.Text}");
            Assert.That(distanceAfter, Is.GreaterThan(fallBackRange - 1.3f), "and not have walked up to it");
        });
    }

    /// <summary>
    ///     The hostile lost behind a wall: last seen far off (past the check range), a solo scavenger watches the way in and holds,
    ///         and does not go to look; last seen near, it goes and looks and sets up no watch. One in company goes and looks either way.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestSoloScavengerChecksNearButWatchesFar(bool far)
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid hostileUid = default, soloUid = default;
        float checkRange = 0f;
        var wallX = 0f;
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() =>
        {
            soloUid = SpawnScavenger(gridUid, 2.5f, 0.5f);
            checkRange = Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid).Solo!.CheckRange;

            // The hostile is seen against the wall, farther from the scavenger than its check range or just inside it (and beyond
            //      the range at which it would press the scavenger into giving ground).
            var hostileX = 2.5f + (far ? checkRange + 3f : checkRange - 0.6f);
            Assert.That(checkRange - 0.6f, Is.GreaterThan(Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid).Solo!.FallBackRange), "setup");
            wallX = hostileX + 1f;
            for (var y = -8; y <= 8; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(wallX, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, hostileX, 0.5f);
            Face(soloUid, hostileUid);
        });

        await WaitForReaction(soloUid, hostileUid);
        var lastSeen = Vector2.Zero;
        var distanceWhenLost = 0f;
        await Server.WaitPost(() =>
        {
            // Where it stood when sight was lost, not where it was put: it strafes a little in a fight.
            lastSeen = transformSystem.GetWorldPosition(hostileUid);
            distanceWhenLost = (transformSystem.GetWorldPosition(soloUid) - lastSeen).Length();
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(wallX + 4f, -3.5f)));
        });

        var soloLog = new PlanLog();
        await Sample(300, (soloUid, soloLog));

        var actuallyFar = distanceWhenLost > checkRange;
        if (actuallyFar != far)
            Assert.Inconclusive($"the scavenger strafed to {distanceWhenLost} tiles from the spot, across its check range of {checkRange}");

        Assert.Multiple(() =>
        {
            Assert.That(soloLog.Watched, Is.EqualTo(far), $"watched the way in: {soloLog.Watched}, far: {far}\n{soloLog.Text}");
            Assert.That(soloLog.Searched, Is.EqualTo(!far), $"went to look: {soloLog.Searched}, far: {far}\n{soloLog.Text}");
        });
    }

    /// <summary>
    ///     A hostile it can see and has no lit target of (it only engages lit ones: here one that shot it in the dark, so it is
    ///         known wherever it is): a solo scavenger does not stand in the open or walk up, it looks for cover with a sight of
    ///         it and watches from there (<c>KsRaidSoloWatchCompound</c>).
    /// </summary>
    [Test]
    public async Task TestSoloScavengerWithAnUnlitTargetTakesCover()
    {
        IgnoreWithoutModule();

        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid scavengerUid = default, hostileUid = default;
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        var startDistance = 0f;
        await Server.WaitPost(() =>
        {
            for (var y = 1; y <= 7; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(13.5f, y + 0.5f)));

            scavengerUid = Server.EntMan.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(11.5f, 0.5f)));
            hostileUid = SpawnHostile(gridUid, 0.5f, 0.5f);
            // Reflection: the field is the perception system's own, and the raid's scavengers do not set it.
            var perceptionComponent = Server.EntMan.GetComponent<Content.Server._KS14.NPC.Perception.NpcPerceptionComponent>(scavengerUid);
            typeof(Content.Server._KS14.NPC.Perception.NpcPerceptionComponent).GetField(nameof(perceptionComponent.RevealAttackers))!
                .SetValue(perceptionComponent, true);
            typeof(Content.Server._KS14.NPC.Perception.NpcPerceptionComponent).GetField(nameof(perceptionComponent.RevealDuration))!
                .SetValue(perceptionComponent, TimeSpan.FromMinutes(1));
            startDistance = (transformSystem.GetWorldPosition(scavengerUid) - transformSystem.GetWorldPosition(hostileUid)).Length();

            // It is shot, in the dark: the hostile is known to it, and unlit.
            var damage = new Content.Shared.Damage.DamageSpecifier(Server.ProtoMan.Index(BluntDamage), 5);
            Server.EntMan.System<DamageableSystem>().TryChangeDamage(scavengerUid, damage, origin: hostileUid);
        });

        var log = new PlanLog();
        await Sample(150, (scavengerUid, log));

        var distance = 0f;
        await Server.WaitPost(() => distance = (transformSystem.GetWorldPosition(scavengerUid) - transformSystem.GetWorldPosition(hostileUid)).Length());

        Assert.Multiple(() =>
        {
            Assert.That(log.UnlitWatch, Is.True, $"it should have watched from cover rather than idle\n{log.Text}");
            Assert.That(log.TookCover, Is.True, $"it should have looked for cover\n{log.Text}");
            Assert.That(distance, Is.GreaterThan(startDistance - 1.5f), "and not have walked up to it");
        });
    }
}
