#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: one full raid of each of the module's themes is made, populated and opened, and every zone that has a
///         room to stand in holds NPCs of the faction its theme means it to. The module's data is not static, so the
///         YAML linter does not demand it of public checkouts; without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidModuleThemesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    // Outer zones are garrisoned by the Syndicate, middle ones by NanoTrasen paramilitary, core ones by the Redacted.
    private readonly string[] _factionOfZone = ["Syndicate", "KsNanoTrasenOperative", "KsRedacted"];

    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task EveryThemeGeneratesAndPopulates()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = new List<KsRaidThemePrototype>();
        foreach (var theme in SProtoMan.EnumeratePrototypes<KsRaidThemePrototype>())
        {
            if (!theme.ID.StartsWith("KsTest"))
                themes.Add(theme);
        }

        themes.Sort((first, second) => string.CompareOrdinal(first.ID, second.ID));
        Assert.That(themes, Is.Not.Empty, "the module has no raid theme");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var factionSystem = Server.System<NpcFactionSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        // One raid per theme, whatever the module's rule lists.
        await Server.WaitPost(() =>
        {
            // The rule's own systems alone write its raids; the list is reached by reflection, as a test of
            // someone else's data has no other way to reshape it.
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var raids = (List<KsRaidEntry>) typeof(KsExtractionRuleComponent).GetField(nameof(KsExtractionRuleComponent.Raids))!.GetValue(rule)!;
            raids.Clear();
            foreach (var theme in themes)
            {
                raids.Add(new KsRaidEntry { Duration = TimeSpan.FromMinutes(10), Themes = [theme.ID] });
            }
        });

        for (var raid = 0; raid < themes.Count; raid++)
        {
            var theme = themes[raid];

            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), $"the raid of {theme.ID} could not be made");

                var mapUid = rule.RaidMapUid!.Value;
                var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(mapUid);
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);
                Assert.That(raidMap.Theme.Id, Is.EqualTo(theme.ID));

                var roomsOfZone = new Dictionary<int, List<KsRaidRoom>>();
                foreach (var room in raidMap.Rooms)
                {
                    if (!roomsOfZone.TryGetValue(room.Zone, out var rooms))
                        roomsOfZone[room.Zone] = rooms = new List<KsRaidRoom>();

                    rooms.Add(room);
                }

                var distances = raidMap.Rooms.ConvertAll(room => room.Distance);
                distances.Sort();

                var npcsOfZone = new int[theme.Zones.Count];
                var query = SEntMan.AllEntityQueryEnumerator<NpcFactionMemberComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out var xform))
                {
                    if (xform.MapUid != mapUid)
                        continue;

                    var tile = mapSystem.TileIndicesFor(mapUid, grid, xform.Coordinates);
                    var room = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(tile));
                    if (room != null && factionSystem.IsMember(uid, _factionOfZone[room.Zone]))
                        npcsOfZone[room.Zone]++;
                }

                TestContext.Out.WriteLine($"{theme.ID} room distances: {string.Join(" ", distances)}; farthest tile {System.Linq.Enumerable.Max(raidMap.Distance.Values)}");
                TestContext.Out.WriteLine($"{theme.ID}: {raidMap.Rooms.Count} rooms, zones {string.Join(", ", roomsOfZone.Keys)}, NPCs of the zone's faction by zone {string.Join("/", npcsOfZone)}");

                for (var zone = 0; zone < theme.Zones.Count; zone++)
                {
                    if (theme.Zones[zone].Npcs.Count == 0)
                        continue;

                    // The zones' distances are set for this theme's maps: a map with no room in one is a theme to retune.
                    Assert.That(roomsOfZone.TryGetValue(zone, out var rooms), Is.True, $"{theme.ID}: no room in zone {zone} (room distances {string.Join(" ", distances)})");

                    var hasSpace = rooms!.Exists(room => room.Tiles.Exists(tile => raidMap.Distance[tile] > theme.NpcSafeDistance));
                    if (hasSpace)
                        Assert.That(npcsOfZone[zone], Is.GreaterThan(0), $"{theme.ID}: no {_factionOfZone[zone]} NPC in the {rooms!.Count} rooms of zone {zone}");
                }

                ruleSystem.ForceEndRaid((ruleUid, rule));
            });

            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < themes.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }
    }
}
