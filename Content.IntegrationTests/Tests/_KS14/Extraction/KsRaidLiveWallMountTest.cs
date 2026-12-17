#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: on the raids the live themes make, every wall mount, whatever placed it (a dungeon layer, a room
///         template, the raid's own fixtures), faces a floor it can be used from. Raids of every theme of the module's
///         rule from a few seeds. Without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidLiveWallMountTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    private const float GenerationCapSeconds = 120f;

    private static readonly int[] Seeds = [1000, 4100, 4200];

    [Test]
    public async Task EveryWallMountOfTheLiveThemesFacesAFloor()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = KsRaidTestHelpers.GetRuleThemes(Pair, _moduleRule);
        Assert.That(themes, Is.Not.Empty, "the rule has no raid theme");

        var raidsToMake = themes.SelectMany(theme => Seeds.Select(seed => (theme, seed))).ToList();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, raidsToMake);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        var problems = new List<string>();
        var total = 0;
        for (var raid = 0; raid < raidsToMake.Count; raid++)
        {
            var (theme, seed) = raidsToMake[raid];
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SComp<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), $"{theme.ID} seed {seed}: the raid could not be made");
                var raidMap = SComp<KsRaidMapComponent>(rule.RaidMapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                problems.AddRange(KsRaidWallMountFacing.FindProblems(SEntMan, grid, out var count, out _)
                    .Select(problem => $"{theme.ID} seed {seed}: {problem}"));
                total += count;
            });

            await Server.WaitPost(() => ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raidsToMake.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }

        foreach (var group in problems.GroupBy(problem => problem.Split(": ")[1].Split(' ')[0]).OrderBy(group => group.Key))
        {
            TestContext.Out.WriteLine($"WALLMOUNT {group.Count()} of {group.Key} face no floor, e.g. {group.First()}");
        }

        TestContext.Out.WriteLine($"WALLMOUNT {total} wall mounts over {raidsToMake.Count} raids, {problems.Count} facing no floor");
        Assert.That(total, Is.GreaterThan(0), "no wall mounts on any raid");
        Assert.That(problems, Is.Empty, "wall mounts face no floor");
    }
}
