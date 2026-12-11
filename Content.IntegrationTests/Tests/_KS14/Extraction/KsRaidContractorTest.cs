#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Contractors;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Who counts as being in the core for the response's zone trigger (<see cref="KsRaidContractorSystem"/>), on the
///         test dungeon's response rule: only a mob that is alive or critical with a player attached. A ghost that
///         used the pad, a body its player left and a dead one are in the raid's contractor set and never count. The
///         arrivals' side of the rule is in <see cref="KsRaidReinforcementTest"/>.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidContractorSystem))]
public sealed class KsRaidContractorTest : GameTest
{
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.ResponseRuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _ghost = "KsTestRaidContractorGhost";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
# A ghost: no mob state.
- type: entity
  id: KsTestRaidContractorGhost
";

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    public enum Contractor
    {
        Alive,
        Critical,
        Ghost,
        Dead,
    }

    /// <summary>
    ///     Each kind of contractor stands in the core. Only the living ones, with a player, set the response off. Every
    ///         other kind is then followed by a living controlled one in the core, which does, so a silence is not a
    ///         response that could not be set off.
    /// </summary>
    [Test]
    public async Task OnlyALivingControlledContractorInTheCoreSetsTheResponseOff([Values] Contractor kind)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, mapUid));
        await Pair.RunTicksSync(SettleTicks);

        var probe = Server.System<KsRaidResponseProbeSystem>();
        await Server.WaitPost(() => probe.Clear());
        var checkSeconds = (float) SComp<KsRaidResponseComponent>(ruleUid).CheckInterval.TotalSeconds * 3f;
        var counts = kind is Contractor.Alive or Contractor.Critical;

        var contractorUid = await DeployToCore(kind == Contractor.Ghost ? _ghost : _mob, mapUid);
        await Server.WaitPost(() =>
        {
            switch (kind)
            {
                case Contractor.Critical:
                    Server.System<MobStateSystem>().ChangeMobState(contractorUid, MobState.Critical);
                    break;
                case Contractor.Dead:
                    Server.System<MobStateSystem>().ChangeMobState(contractorUid, MobState.Dead);
                    break;
            }
        });

        await RunSeconds(checkSeconds);
        if (counts)
        {
            Assert.That(probe.Triggered, Is.Not.Empty, $"a {kind} contractor in the core should set the response off");
            return;
        }

        Assert.That(probe.Triggered, Is.Empty, $"a {kind} contractor in the core set the response off");

        await DeployToCore(_mob, mapUid);
        await RunSeconds(checkSeconds);
        Assert.That(probe.Triggered, Is.Not.Empty, "precondition: a living controlled contractor in the core sets the response off");
    }

    /// <summary>
    ///     A body its player left (a disconnect, or ghosting) keeps counting for the rule's grace and not after, a dead one never
    ///         does, and a player taking the body again clears the grace.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task ABodyItsPlayerLeftCountsOnlyForTheGrace(bool dies, bool reattaches)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, mapUid));
        var grace = (float) SComp<KsExtractionRuleComponent>(ruleUid).ContractorLeaveGrace.TotalSeconds;
        Assert.That(grace, Is.GreaterThan(4f), "setup: the test rule has a grace to measure");

        var contractorUid = await DeployToCore(_mob, mapUid);
        var contractorSystem = Server.System<KsRaidContractorSystem>();
        var present = false;
        async Task ReadPresent() => await Server.WaitPost(() => present = contractorSystem.IsPresent(contractorUid, mapUid));

        await ReadPresent();
        Assert.That(present, Is.True, "precondition: controlled, it counts");

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, null));
        await RunSeconds(1f);
        await ReadPresent();
        Assert.That(present, Is.True, "its player just left: it still counts");

        if (dies)
        {
            await Server.WaitPost(() => Server.System<MobStateSystem>().ChangeMobState(contractorUid, MobState.Dead));
            await ReadPresent();
            Assert.That(present, Is.False, "dead, it stops counting at once, grace or not");
            return;
        }

        if (reattaches)
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, contractorUid));
            await RunSeconds(grace + 2f);
            await ReadPresent();
            Assert.That(present, Is.True, "a player took it again: it counts past the old grace");
            Assert.That(Server.EntMan.HasComponent<KsRaidContractorGraceComponent>(contractorUid), Is.False, "and the grace is cleared");
            return;
        }

        await RunSeconds(grace - 3f);
        await ReadPresent();
        Assert.That(present, Is.True, "before the grace is over it still counts");

        await RunSeconds(5f);
        await ReadPresent();
        Assert.That(present, Is.False, "after the grace it is only a body");
    }

    /// <summary>
    ///     Sends a new mob through the pad's own path, hands it to the test's player and stands it in the core.
    /// </summary>
    private async Task<EntityUid> DeployToCore(EntProtoId prototype, EntityUid mapUid)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(prototype, testMap.GridCoords);
            Assert.That(Server.System<KsRaidDeployPadSystem>().TryDeploy(mobUid), Is.True, "the contractor should deploy");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);

            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var tile = raidMap.Rooms.First(room => room.Role == KsRaidRoomRole.Core).Tiles[0];
            var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(mobUid, coordinates);
        });

        await Pair.RunTicksSync(1);
        return mobUid;
    }
}
