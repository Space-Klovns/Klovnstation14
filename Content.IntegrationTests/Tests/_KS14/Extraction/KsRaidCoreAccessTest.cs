#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The structural core of a generated raid map can be entered: every connector room has both its doors, as doors,
///         and every core room can be walked to from an insertion, security gates and fields taken as open. The SS-X04
///         map seen wrong in game is also checked for rooms the power bus should light and cannot.
/// </summary>
[TestFixture]
public sealed class KsRaidCoreAccessTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _sealedCoreRule = KsRaidTestPrototypes.Ids.SealedCoreRuleId;
    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly ProtoId<KsRaidThemePrototype> _ssx04 = "KsRaidThemeSsx04";
    private readonly ProtoId<KsRaidThemePrototype> _snowyLabs = "KsRaidThemeSnowyLabs";

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     The public sealed config's core, over a few seeds.
    /// </summary>
    [Test]
    public async Task GeneratedCoreCanBeEntered()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _sealedCoreRule);
        var raids = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Raids.Count;

        for (var raid = 0; raid < raids; raid++)
        {
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), "a raid could not be made");
                CheckCoreAccess(rule.RaidMapUid!.Value);
                Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
            });

            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raids ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }
    }

    /// <summary>
    ///     Seen in game: a connector room of this map had no outer door, and a lab of the middle zone had no light.
    /// </summary>
    [Test]
    public async Task Ssx04Seed1001CoreCanBeEnteredAndIsLit()
    {
        await ModuleRaidCoreCanBeEntered(_ssx04, 1001, checkLights: true);
    }

    /// <summary>
    ///     Seen in game: rooms of this map's generic core had no doors where doors were expected.
    /// </summary>
    [Test]
    public async Task SnowyLabsSeed7CoreCanBeEntered()
    {
        await ModuleRaidCoreCanBeEntered(_snowyLabs, 7, checkLights: false);
    }

    private async Task ModuleRaidCoreCanBeEntered(ProtoId<KsRaidThemePrototype> theme, int seed, bool checkLights)
    {
        if (!SProtoMan.HasIndex(_moduleRule) || !SProtoMan.HasIndex(theme))
        {
            Assert.Ignore($"{theme} is module data and the module is not here.");
            return;
        }

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        await Server.WaitPost(() =>
        {
            // Reached by reflection, as a test of someone else's data has no other way to reshape it
            // (KsRaidModuleThemesTest does the same).
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var raids = (List<KsRaidEntry>) typeof(KsExtractionRuleComponent).GetField(nameof(KsExtractionRuleComponent.Raids))!.GetValue(rule)!;
            raids.Clear();
            raids.Add(new KsRaidEntry { Duration = TimeSpan.FromMinutes(10), Themes = [theme], Seed = seed });
            Server.System<KsExtractionRuleSystem>().SkipIntermission((ruleUid, rule));
        });

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        await Server.WaitAssertion(() =>
        {
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            Assert.That(rule.RaidIndex, Is.EqualTo(0), "the raid could not be made");
            var mapUid = rule.RaidMapUid!.Value;
            TestContext.Out.WriteLine($"{theme} seed {seed}: map seed {SEntMan.GetComponent<KsRaidMapComponent>(mapUid).Seed}");
            CheckCoreAccess(mapUid);

            // Only an atlas theme's rooms are ours to light: upstream's room maps leave some dark.
            var unlitRooms = checkLights ? KsRaidTestHelpers.FindUnlitPoweredRooms(Pair, mapUid) : new List<string>();
            Assert.That(unlitRooms, Is.Empty, $"rooms in powered zones with no bus-fed light:\n{string.Join("\n", unlitRooms)}");
            KsRaidTestHelpers.SleepNpcs(Pair, mapUid);
            Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
        });

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished,
            (float) SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
    }

    private void CheckCoreAccess(EntityUid mapUid)
    {
        var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(mapUid);
        Assert.That(raidMap.CoreBounds, Is.Not.Null, "setup: the map has no core");

        var problems = KsRaidTestHelpers.FindCoreAccessProblems(Pair, mapUid);
        Assert.That(problems, Is.Empty, $"{raidMap.Theme} map seed {raidMap.Seed}:\n{string.Join("\n", problems)}");
    }
}
