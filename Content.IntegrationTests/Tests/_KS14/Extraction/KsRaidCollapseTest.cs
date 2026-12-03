#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The end of a raid with a player still in it: the purge kills them, they are taken off the map as a ghost to a
///         return point before it is deleted, and can respawn into a new body. Mechanism test, on the test rules; the
///         return point is the real marker, as it has no settings.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsRaidCollapseTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _respawnRule = KsRaidTestPrototypes.Ids.RespawnRuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    /// <summary>
    ///     Game time generation may take, every attempt included; generous rather than tuned.
    /// </summary>
    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task PurgeKillsEvacuatesAndDeletes()
    {
        var session = ServerSession!;
        var testMap = await Pair.CreateTestMap();

        EntityUid returnPointUid = default;
        await Server.WaitPost(() => returnPointUid = SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords));

        await KsRaidTestHelpers.StartRule(Pair, _respawnRule);
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        var raidMapUid = rule.RaidMapUid!.Value;

        // The player, in a body inside the raid.
        EntityUid mobUid = default, mindUid = default;
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<KsRaidLayoutSystem>().TryPickInsertionTile(raidMapUid, out var insertion), Is.True);
            mobUid = SEntMan.SpawnEntity(_mob, insertion);

            var mindSystem = SEntMan.System<SharedMindSystem>();
            mindUid = mindSystem.CreateMind(session.UserId);
            mindSystem.TransferTo(mindUid, mobUid);
        });

        await Pair.RunTicksSync(3);
        Assert.That(session.AttachedEntity, Is.EqualTo(mobUid), "precondition: the player is in the raid");

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule)));

        // Dead while the raid is still collapsing, so by the purge rather than at the map's deletion.
        var mobStateSystem = Server.System<MobStateSystem>();
        var diedDuringPurge = false;
        var collapsingTicks = 0;
        var purgeDamage = 0f;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) rule.CollapseGrace.TotalSeconds * 2f + 5f);
        for (var tick = 0; tick < capTicks; tick++)
        {
            await Pair.RunTicksSync(1);

            var phase = KsRaidTestHelpers.GetPhase(Pair, ruleUid);
            if (phase is not (KsRaidPhase.Active or KsRaidPhase.Collapsing))
                break;

            if (phase != KsRaidPhase.Collapsing)
                continue;

            collapsingTicks++;
            if (mobStateSystem.IsDead(mobUid))
                diedDuringPurge = true;

            purgeDamage = (float) Server.System<DamageableSystem>().GetTotalDamage(mobUid);
        }

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(diedDuringPurge, Is.True,
                $"the purge should kill whoever is still in the raid before the map goes (collapsing for {collapsingTicks} ticks, {purgeDamage} damage dealt)");
            Assert.That(SEntMan.EntityExists(raidMapUid), Is.False, "the raid map should be deleted");
            Assert.That(SEntMan.EntityExists(mindUid), Is.True, "the player's mind should outlive the raid map");

            Assert.That(session.AttachedEntity, Is.Not.Null, "the player should be attached to something");
            var ghostUid = session.AttachedEntity!.Value;
            Assert.That(SEntMan.HasComponent<GhostComponent>(ghostUid), Is.True, "the player should be a ghost");

            var transformSystem = Server.System<SharedTransformSystem>();
            Assert.That(SEntMan.GetComponent<TransformComponent>(ghostUid).MapUid, Is.EqualTo(testMap.MapUid), "the ghost should be on the return point's map");
            Assert.That((transformSystem.GetWorldPosition(ghostUid) - transformSystem.GetWorldPosition(returnPointUid)).Length(), Is.LessThan(0.01f),
                "the ghost should be at the return point");

            Assert.That(Server.System<ServerGhostRespawnSystem>().IsSessionPendingRespawn(session), Is.True, "dying in the raid should start the respawn timer");
        });

        // Respawning gives a new body.
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new GhostRespawnActMessage()));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.Not.Null, "the player should be attached to something");
            var bodyUid = session.AttachedEntity!.Value;
            Assert.That(bodyUid, Is.Not.EqualTo(mobUid));
            Assert.That(SEntMan.HasComponent<GhostComponent>(bodyUid), Is.False, "respawning should leave the ghost");
            Assert.That(SEntMan.HasComponent<MobStateComponent>(bodyUid) && mobStateSystem.IsAlive(bodyUid), Is.True, "respawning should give a living body");
        });
    }

    /// <summary>
    ///     A player only visiting a mob in the raid, with their own living body elsewhere: the collapse sends them back
    ///         to that body, rather than taking it as theirs and leaving them a ghost cut off from it.
    /// </summary>
    [Test]
    public async Task VisitorGoesBackToTheirOwnBody()
    {
        var session = ServerSession!;
        var testMap = await Pair.CreateTestMap();

        await Server.WaitPost(() => SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords));

        await KsRaidTestHelpers.StartRule(Pair, _respawnRule);
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        var raidMapUid = rule.RaidMapUid!.Value;

        // The player's own body, off the raid map, and the mob in the raid they visit.
        EntityUid ownBodyUid = default, visitedUid = default, mindUid = default;
        await Server.WaitPost(() =>
        {
            ownBodyUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
            // The test map has no air: the body must outlast the raid.
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(ownBodyUid);

            Assert.That(Server.System<KsRaidLayoutSystem>().TryPickInsertionTile(raidMapUid, out var insertion), Is.True);
            visitedUid = SEntMan.SpawnEntity(_mob, insertion);

            var mindSystem = SEntMan.System<SharedMindSystem>();
            mindUid = mindSystem.CreateMind(session.UserId);
            mindSystem.TransferTo(mindUid, ownBodyUid);
            mindSystem.Visit(mindUid, visitedUid);
        });

        await Pair.RunTicksSync(3);
        Assert.That(session.AttachedEntity, Is.EqualTo(visitedUid), "precondition: the player is visiting the raid");

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule)));

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) rule.CollapseGrace.TotalSeconds * 2f + 5f);
        for (var tick = 0; tick < capTicks && SEntMan.EntityExists(raidMapUid); tick++)
        {
            await Pair.RunTicksSync(1);
        }

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(raidMapUid), Is.False, "precondition: the raid map is deleted");
            Assert.That(SEntMan.GetComponent<MindComponent>(mindUid).OwnedEntity, Is.EqualTo(ownBodyUid),
                "the player lost their own body to the raid they were only visiting");
            Assert.That(session.AttachedEntity, Is.EqualTo(ownBodyUid), "the player should be back in their own body");
            Assert.That(Server.System<MobStateSystem>().IsAlive(ownBodyUid), Is.True, "the player's own body should be untouched");
        });
    }
}
