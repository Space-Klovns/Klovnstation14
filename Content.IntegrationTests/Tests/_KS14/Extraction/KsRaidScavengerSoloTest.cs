#nullable enable
using System.Linq;
using System.Numerics;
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
public sealed class KsRaidScavengerSoloTest : KsRaidSoloTestBase
{
    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";

    private static readonly ProtoId<Content.Shared.Damage.Prototypes.DamageTypePrototype> BluntDamage = "Blunt";

    protected override EntProtoId MobPrototype => _scavenger;
    protected override EntProtoId HostilePrototype => NanoTrasenMob;
    protected override ProtoId<HTNCompoundPrototype> ModuleRoot => _scavengerRoot;

    protected override bool IsUnlitWatchPlan(HTNPlan plan)
    {
        return plan.BranchTraversalRecord.FirstOrDefault() == 3; // KsRaidSoloWatchCompound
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

            soloUid = SpawnMob(gridUid, 7.5f, 0.5f);
            companyUid = SpawnMob(gridUid, 7.5f, -29.5f);
            SpawnMob(gridUid, 7.5f, -27.5f); // its company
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
            scavengerUid = SpawnMob(gridUid, 8.5f, 0.5f);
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
        // Held there until it has given ground (up to a generous cap) (the scavenger's own backing off would otherwise end the pressing at once).
        for (var step = 0; step < 20 && !pressedLog.FellBack; step++)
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
            soloUid = SpawnMob(gridUid, 2.5f, 0.5f);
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
    ///     A far hostile lost while the watch is still re-arming (it has just watched, and may not again): the scavenger does not
    ///         go to look either, which is the search branch's gate on a far lost contact. Without the gate it would walk up to
    ///         the spot it is not meant to chase, the watch being unavailable. With <paramref name="movedNear"/>, it is then put
    ///         inside its check range of the spot, as an idle wander can take it: far or near is judged from where it lost sight.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TestSoloScavengerDoesNotChaseAFarContactWhileTheWatchRearms(bool movedNear)
    {
        IgnoreWithoutModule();

        var gridUid = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(40, 10));
        EntityUid hostileUid = default, soloUid = default;
        var wallX = 0f;
        var checkRange = 0f;
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        await Server.WaitPost(() =>
        {
            soloUid = SpawnMob(gridUid, 2.5f, 0.5f);
            checkRange = Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid).Solo!.CheckRange;
            var hostileX = 2.5f + checkRange + 3f;
            wallX = hostileX + 1f;
            for (var y = -8; y <= 8; y++)
                Server.EntMan.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(wallX, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, hostileX, 0.5f);
            Face(soloUid, hostileUid);
        });

        await WaitForReaction(soloUid, hostileUid);
        await Server.WaitPost(() =>
        {
            // It has just watched: reflection, as the field is the system's own.
            var fairnessComponent = Server.EntMan.GetComponent<KsNpcFairnessComponent>(soloUid);
            typeof(KsNpcFairnessComponent).GetField(nameof(fairnessComponent.SoloAmbushReadyAt))!
                .SetValue(fairnessComponent, Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime + TimeSpan.FromMinutes(5));
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(wallX + 4f, -3.5f)));
        });

        if (movedNear)
        {
            // Once it has lost sight (the next perception update), within its check range of the spot it was lost at.
            await Pair.RunTicksSync(15);
            await Server.WaitPost(() =>
            {
                var lostAt = Server.EntMan.System<Content.Server._KS14.NPC.Perception.NpcPerceptionSystem>()
                    .TryGetContact(soloUid, hostileUid, out var contact) && contact.State == Content.Shared._KS14.NPC.NpcContactState.Lost
                    ? transformSystem.ToMapCoordinates(contact.LastKnownCoordinates).Position
                    : Vector2.NaN;
                Assert.That(float.IsNaN(lostAt.X), Is.False, "setup: the scavenger should have lost sight of the hostile");
                transformSystem.SetWorldPosition(soloUid, lostAt - new Vector2(checkRange - 2f, 0f));
            });
        }

        var log = new PlanLog();
        await Sample(300, (soloUid, log));

        Assert.That(log.Searched, Is.False, $"a far contact is not walked up to, whether or not the watch is available\n{log.Text}");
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
