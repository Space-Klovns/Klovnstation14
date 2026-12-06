#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.UnitTesting;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     How a raid map is made over time: the population is spread over ticks, and an attempt that throws costs only
///         that attempt. Mechanism tests, on the test themes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidGenerationJob))]
public sealed class KsRaidGenerationJobTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _crowdedRule = KsRaidTestPrototypes.Ids.CrowdedRuleId;
    private readonly EntProtoId _flakyRule = KsRaidTestPrototypes.Ids.FlakyRuleId;
    private readonly EntProtoId _npcA = KsRaidTestPrototypes.Ids.NpcAId;

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     A theme that fills every free tile with NPCs spawns them a few a tick, not all in one, and the raid still
    ///         opens with every one of them readied.
    /// </summary>
    [Test]
    public async Task PopulationIsSpreadOverTicks()
    {
        var gameTiming = Server.ResolveDependency<IGameTiming>();
        var spawnsOfTick = new Dictionary<GameTick, int>();
        var spawned = new List<EntityUid>();

        void OnEntityInitialized(Entity<MetaDataComponent> entity)
        {
            if (entity.Comp.EntityPrototype?.ID != _npcA.Id)
                return;

            spawnsOfTick[gameTiming.CurTick] = spawnsOfTick.GetValueOrDefault(gameTiming.CurTick) + 1;
            spawned.Add(entity.Owner);
        }

        SEntMan.EntityInitialized += OnEntityInitialized;
        try
        {
            var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _crowdedRule);
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(0), "the first raid should have opened");
                var mapUid = rule.RaidMapUid!.Value;

                var maxPerTick = 0;
                foreach (var count in spawnsOfTick.Values)
                {
                    maxPerTick = Math.Max(maxPerTick, count);
                }

                TestContext.Out.WriteLine($"{spawned.Count} NPCs over {spawnsOfTick.Count} ticks, at most {maxPerTick} in one");

                // Enough to need several ticks, or the bound proves nothing.
                Assert.That(spawned.Count, Is.GreaterThan(KsRaidGenerationJob.PopulationSpawnsPerTick * 3),
                    "setup: the crowded theme should spawn many NPCs");
                Assert.That(maxPerTick, Is.LessThanOrEqualTo(KsRaidGenerationJob.PopulationSpawnsPerTick),
                    $"{maxPerTick} NPCs were spawned in one tick, past the population's budget of {KsRaidGenerationJob.PopulationSpawnsPerTick}");

                // Readied once the last is spawned: on the open map, none offers a ghost role.
                var onMap = 0;
                foreach (var npcUid in spawned)
                {
                    if (SEntMan.Deleted(npcUid) || SEntMan.GetComponent<TransformComponent>(npcUid).MapUid != mapUid)
                        continue;

                    onMap++;
                    Assert.That(SEntMan.HasComponent<GhostRoleComponent>(npcUid), Is.False, $"{SEntMan.ToPrettyString(npcUid)} still offers a ghost role");
                }

                Assert.That(onMap, Is.Positive, "no spawned NPC is on the raid map");

                Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
            });
        }
        finally
        {
            SEntMan.EntityInitialized -= OnEntityInitialized;
        }
    }

    /// <summary>
    ///     The first attempt throws as its NPC spawns: that attempt's map goes, and the raid opens on the next seed's.
    /// </summary>
    [Test]
    public async Task AnAttemptThatThrowsCostsOnlyThatAttempt()
    {
        // The failed attempt is logged as the error it is; that log is this test's subject, not a failure.
        await OverrideCVar(Side.Server, RTCVars.FailureLogLevel, LogLevel.Fatal);

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _flakyRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitAssertion(() =>
        {
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            Assert.That(rule.RaidIndex, Is.EqualTo(0), "the raid should open, not be skipped");

            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(rule.RaidMapUid!.Value);
            Assert.That(raidMap.Attempts, Is.EqualTo(2), "the raid should be the second attempt's map");

            var maps = 0;
            var query = SEntMan.AllEntityQueryEnumerator<KsRaidMapComponent>();
            while (query.MoveNext(out _))
            {
                maps++;
            }

            Assert.That(maps, Is.EqualTo(1), "the failed attempt's map should be deleted");

            Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
        });
    }
}
