#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Light.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the module's sectored raids are dotted with lit yellow hazard lights at their hazards. Full raids of
///         each theme from fixed seeds: every light is shining at the start (the plant is on), a raid has at least
///         <see cref="MinLights"/> of them, and every kind of gate, connector fixture and tripwire a raid has is marked
///         by at least one over the seeds. Without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidLiveHazardLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly EntProtoId _stockLight = "PoweredLightHazardYellow";

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    /// <summary>
    ///     The fewest lit hazard lights any raid of the module has: the plant's, the turret signs', and some at the gates.
    /// </summary>
    private const int MinLights = 6;

    /// <summary>
    ///     How far, in tiles on either axis, a light of a fixture may stand from any of its tiles.
    /// </summary>
    private const int MarkReach = 2 * KsRaidHazardLightSystem.MountReach + 1;

    private static readonly int[] Seeds = [1000, 4100, 4200];

    [Test]
    public async Task LiveRaidsHaveManyLitHazardLightsAtTheirHazards()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = KsRaidTestHelpers.GetRuleThemes(Pair, _moduleRule).FindAll(theme => theme.HasRingZones());
        Assert.That(themes, Is.Not.Empty, "the module has no sectored raid theme");
        var raids = themes.SelectMany(theme => Seeds.Select(seed => (theme, seed))).ToList();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, raids);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        var marked = new Dictionary<string, (int Fixtures, int Marked)>();
        for (var raid = 0; raid < raids.Count; raid++)
        {
            var (theme, seed) = raids[raid];
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
            await Pair.RunTicksSync(SettleTicks);
            await Server.WaitAssertion(() => CountRaid(SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value, $"{theme.ID} seed {seed}", marked));
            await Server.WaitPost(() => ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raids.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }

        foreach (var (kind, (fixtures, markedCount)) in marked)
        {
            TestContext.Out.WriteLine($"{kind}: {markedCount} of {fixtures} marked by a light over {raids.Count} raids");
            // A connector's gate stands in its room, which takes no hazard light: its jamb spots are reserved.
            if (kind == nameof(KsRaidSecurityKind.ConnectorGate))
                continue;

            Assert.That(markedCount, Is.GreaterThan(0), $"no {kind} out of {fixtures} has a hazard light by it");
        }
    }

    private void CountRaid(EntityUid mapUid, string label, Dictionary<string, (int Fixtures, int Marked)> marked)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var gridUid = raidMap.GridUid == default ? mapUid : raidMap.GridUid;
        var grid = SComp<MapGridComponent>(gridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();

        var lights = new List<Vector2i>();
        var query = SEntMan.AllEntityQueryEnumerator<PoweredLightComponent, MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var poweredLightComponent, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || metaDataComponent.EntityPrototype?.ID != _stockLight.Id)
                continue;

            Assert.That(poweredLightComponent.CurrentLit, Is.True, $"{label}: a hazard light is dark at the raid's start");
            lights.Add(mapSystem.TileIndicesFor(gridUid, grid, transformComponent.Coordinates));
        }

        Assert.That(lights, Has.Count.AtLeast(MinLights), $"{label}: lit hazard lights");
        TestContext.Out.WriteLine($"{label}: {lights.Count} lit hazard lights");

        var hazard = SComp<KsRaidHazardComponent>(mapUid);
        var sites = new List<(string Kind, List<Vector2i> Tiles)>();
        if (SEntMan.TryGetComponent<KsRaidSecurityComponent>(mapUid, out var security))
            sites.AddRange(security.Fixtures.Select(fixture => (fixture.Kind.ToString(), fixture.Tiles)));

        foreach (var postUid in hazard.Tripwires)
        {
            sites.Add(("Tripwire", [mapSystem.TileIndicesFor(gridUid, grid, SComp<TransformComponent>(postUid).Coordinates)]));
        }

        foreach (var (kind, tiles) in sites)
        {
            var isMarked = lights.Exists(light => tiles.Exists(tile => Math.Max(Math.Abs(light.X - tile.X), Math.Abs(light.Y - tile.Y)) <= MarkReach));
            var (fixtures, markedCount) = marked.GetValueOrDefault(kind);
            marked[kind] = (fixtures + 1, markedCount + (isMarked ? 1 : 0));
        }
    }
}
