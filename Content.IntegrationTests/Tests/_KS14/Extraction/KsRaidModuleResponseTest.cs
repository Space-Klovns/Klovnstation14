#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Extraction;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the module's response force, sent into a raid of each of the module rule's themes, comes through as the
///         rule's squads of Redacted, who see in the dark, form a squad at each site, and set off for the centre. The
///         module's data is not static, so the YAML linter does not demand it of public checkouts; without the module
///         the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidModuleResponseTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly ProtoId<NpcFactionPrototype> _redacted = "KsRedacted";

    private const float GenerationCapSeconds = 120f;
    private const float SlackSeconds = 5f;

    /// <summary>
    ///     How long the squads are given to make headway, in seconds.
    /// </summary>
    private const float TravelSeconds = 40f;

    /// <summary>
    ///     Tiles closer to the centre a squad must get than it came in: more than shuffling about in a fight.
    /// </summary>
    private const float MinHeadway = 5f;

    // Fixed, so a failure is the same failure on every run.
    private const int Seed = 4243;

    [Test]
    public async Task TheRedactedComeThroughAndHeadForTheCentre()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var moduleRule, SEntMan.ComponentFactory), Is.True);
        var themes = moduleRule!.Raids.SelectMany(raidEntry => raidEntry.Themes).Distinct().OrderBy(theme => theme.Id, StringComparer.Ordinal).ToList();
        Assert.That(themes, Is.Not.Empty, "the module has no raid theme");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var responseSystem = Server.System<KsRaidResponseSystem>();
        var factionSystem = Server.System<NpcFactionSystem>();
        var squadSystem = Server.System<NpcSquadSystem>();
        var transformSystem = Server.System<SharedTransformSystem>();
        var mapSystem = Server.System<SharedMapSystem>();
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var tickRate = KsRaidTestHelpers.SecondsToTicks(Pair, 1f);

        await Server.WaitPost(() =>
        {
            // The rule's own systems alone write its raids; the list is reached by reflection, as a test of someone
            // else's data has no other way to reshape it.
            var rule = SComp<KsExtractionRuleComponent>(ruleUid);
            var raids = (List<KsRaidEntry>) typeof(KsExtractionRuleComponent).GetField(nameof(KsExtractionRuleComponent.Raids))!.GetValue(rule)!;
            raids.Clear();
            foreach (var theme in themes)
            {
                raids.Add(new KsRaidEntry { Duration = TimeSpan.FromMinutes(10), Themes = [theme], Seed = Seed });
            }
        });

        for (var raid = 0; raid < themes.Count; raid++)
        {
            var label = $"{themes[raid].Id} from seed {Seed}";
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var state = SComp<KsRaidResponseStateComponent>(mapUid);

            // The raid's own NPCs are cleared away, so the Redacted's way is what is measured, not a fight on it.
            await Server.WaitPost(() =>
            {
                var npcs = new List<EntityUid>();
                var npcQuery = SEntMan.AllEntityQueryEnumerator<HTNComponent, TransformComponent>();
                while (npcQuery.MoveNext(out var npcUid, out _, out var transformComponent))
                {
                    if (transformComponent.MapUid == mapUid)
                        npcs.Add(npcUid);
                }

                foreach (var npcUid in npcs)
                {
                    SEntMan.DeleteEntity(npcUid);
                }

                Assert.That(responseSystem.TryFire(mapUid), Is.True, $"{label}: the response should be sent");
            });

            var waitTicks = (int) ((response.Delay + response.TelegraphTime).TotalSeconds + SlackSeconds) * tickRate;
            for (var tick = 0; tick < waitTicks && state.Phase is KsRaidResponsePhase.Triggered or KsRaidResponsePhase.Inbound; tick++)
            {
                await Pair.RunTicksSync(1);
            }

            var startDistances = new List<float>();
            var centre = default(MapCoordinates);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var grid = SComp<MapGridComponent>(raidMap.GridUid);
                centre = transformSystem.ToMapCoordinates(mapSystem.GridTileToLocal(raidMap.GridUid, grid, state.Centre));

                Assert.That(state.Squads, Has.Count.EqualTo(response.SquadCount), $"{label}: every squad should come through");
                foreach (var squad in state.Squads)
                {
                    Assert.That(squad.Members, Has.Count.EqualTo(response.Squad.Count), $"{label}: every member should come through");
                    foreach (var memberUid in squad.Members)
                    {
                        Assert.That(factionSystem.IsMember(memberUid, _redacted), Is.True, $"{label}: the response should be Redacted");
                    }

                    // At once, not left to whether they see each other first.
                    var squadUids = squad.Members.Select(memberUid => squadSystem.TryGetSquad(memberUid, out var squadEntity) ? squadEntity.Value.Owner : EntityUid.Invalid).Distinct().ToList();
                    Assert.That(squadUids, Has.Count.EqualTo(1).And.Not.Contains(EntityUid.Invalid), $"{label}: each site's members should come through as one squad");

                    startDistances.Add(squad.Members.Min(memberUid => (transformSystem.GetWorldPosition(memberUid) - centre.Position).Length()));
                }
            });

            // The night-vision goggles take effect on equip.
            await Pair.RunTicksSync(3 * tickRate);
            await Server.WaitAssertion(() =>
            {
                foreach (var squad in state.Squads)
                {
                    foreach (var memberUid in squad.Members)
                    {
                        Assert.That(SComp<NpcPerceptionComponent>(memberUid).DarkVision, Is.GreaterThan(0f), $"{label}: the Redacted should see in the dark");
                    }
                }
            });

            // The closest each squad gets: a way round a wall can take it further off for a while.
            var closest = new List<float>(startDistances);
            for (var second = 0; second < TravelSeconds; second++)
            {
                await Pair.RunTicksSync(tickRate);
                await Server.WaitPost(() =>
                {
                    for (var squad = 0; squad < state.Squads.Count; squad++)
                    {
                        foreach (var memberUid in state.Squads[squad].Members)
                        {
                            if (!SEntMan.Deleted(memberUid))
                                closest[squad] = MathF.Min(closest[squad], (transformSystem.GetWorldPosition(memberUid) - centre.Position).Length());
                        }
                    }
                });
            }

            await Server.WaitAssertion(() =>
            {
                for (var squad = 0; squad < state.Squads.Count; squad++)
                {
                    Assert.That(closest[squad], Is.LessThan(startDistances[squad] - MinHeadway),
                        $"{label}: squad {squad} should have made headway to the centre ({startDistances[squad]} -> {closest[squad]})");
                }

                KsRaidTestHelpers.SleepNpcs(Pair, mapUid);
                ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)));
            });

            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < themes.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }
    }
}
