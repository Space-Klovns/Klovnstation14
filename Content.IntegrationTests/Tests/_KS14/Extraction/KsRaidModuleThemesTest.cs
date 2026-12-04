#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Squad;
using Content.Shared._KS14.Extraction;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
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
///     Content: full raids of each of the module's themes are made, populated and opened, from a few fixed seeds each,
///         and every zone of the theme has a room, and holds NPCs where a room of it has space beyond the safe radius. Each raid has
///         no Redacted yet, more scavengers than NanoTrasen paramilitary, and elites within the cap. The module's data is not static, so the YAML linter does not
///         demand it of public checkouts; without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidModuleThemesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly ProtoId<NpcFactionPrototype> _redacted = "KsRedacted";
    private readonly ProtoId<NpcFactionPrototype> _nanoTrasen = "KsNanoTrasenOperative";
    private readonly ProtoId<NpcFactionPrototype> _syndicate = "Syndicate";

    // The theme built from the module's own room atlas (Tools/_KS14/Extraction/ssx04.ascii).
    private readonly ProtoId<KsRaidThemePrototype> _atlasTheme = "KsRaidThemeSsx04";

    private const float GenerationCapSeconds = 120f;

    // Fixed, so a failure is the same failure on every run; far apart, as a failed attempt tries the next seed.
    private static readonly int[] Seeds = [1000, 2000, 3000];

    [Test]
    public async Task EveryThemeGeneratesAndPopulates()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        // The themes the module's own rule draws its raids from.
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var moduleRule, SEntMan.ComponentFactory), Is.True);
        var themes = new List<KsRaidThemePrototype>();
        foreach (var raidEntry in moduleRule!.Raids)
        {
            foreach (var themeId in raidEntry.Themes)
            {
                var theme = SProtoMan.Index(themeId);
                if (!themes.Contains(theme))
                    themes.Add(theme);
            }
        }

        themes.Sort((first, second) => string.CompareOrdinal(first.ID, second.ID));
        Assert.That(themes, Is.Not.Empty, "the module has no raid theme");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var factionSystem = Server.System<NpcFactionSystem>();
        var mapSystem = Server.System<SharedMapSystem>();

        // One raid per theme and seed, whatever the module's rule lists.
        var raidsToMake = new List<(KsRaidThemePrototype Theme, int Seed)>();
        foreach (var theme in themes)
        {
            foreach (var seed in Seeds)
            {
                raidsToMake.Add((theme, seed));
            }
        }

        await Server.WaitPost(() =>
        {
            // The rule's own systems alone write its raids; the list is reached by reflection, as a test of
            // someone else's data has no other way to reshape it.
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var raids = (List<KsRaidEntry>) typeof(KsExtractionRuleComponent).GetField(nameof(KsExtractionRuleComponent.Raids))!.GetValue(rule)!;
            raids.Clear();
            foreach (var (theme, seed) in raidsToMake)
            {
                raids.Add(new KsRaidEntry { Duration = TimeSpan.FromMinutes(10), Themes = [theme.ID], Seed = seed });
            }
        });

        for (var raid = 0; raid < raidsToMake.Count; raid++)
        {
            var (theme, seed) = raidsToMake[raid];

            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), $"the raid of {theme.ID} from seed {seed} could not be made");

                var mapUid = rule.RaidMapUid!.Value;
                var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(mapUid);
                var gridUid = raidMap.GridUid;
                var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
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

                // Zone of each NPC, and what kind: Redacted, NanoTrasen elite (the ones that lead a squad), NanoTrasen
                // basic, or scavenger (what is left of the Syndicate).
                var npcsOfZone = new int[theme.Zones.Count];
                int scavengers = 0, basicNt = 0, eliteNt = 0, redacted = 0;
                var query = SEntMan.AllEntityQueryEnumerator<NpcFactionMemberComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out var transformComponent))
                {
                    if (transformComponent.MapUid != mapUid)
                        continue;

                    if (factionSystem.IsMember(uid, _redacted))
                        redacted++;
                    else if (factionSystem.IsMember(uid, _nanoTrasen))
                    {
                        if (SEntMan.TryGetComponent<NpcSquadMemberComponent>(uid, out var squadMemberComponent) && squadMemberComponent.CanLead)
                            eliteNt++;
                        else
                            basicNt++;
                    }
                    else if (factionSystem.IsMember(uid, _syndicate))
                        scavengers++;
                    else
                        continue;

                    var tile = mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
                    var room = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(tile));
                    if (room != null)
                        npcsOfZone[room.Zone]++;
                }

                // What the theme lets a raid hold of its capped kinds, which the elites are: a cap is per entity and
                // per raid, whichever zones list it, so each entity counts once, at the largest cap any entry gives it.
                var capOfEntity = new Dictionary<EntProtoId, int>();
                foreach (var zone in theme.Zones)
                {
                    foreach (var entry in zone.Npcs)
                    {
                        if (entry.MaxPerRaid is { } max)
                            capOfEntity[entry.Entity] = Math.Max(max, capOfEntity.GetValueOrDefault(entry.Entity));
                    }
                }

                var eliteCap = 0;
                foreach (var cap in capOfEntity.Values)
                {
                    eliteCap += cap;
                }

                var roomsByZone = new int[theme.Zones.Count];
                foreach (var (zone, rooms) in roomsOfZone)
                {
                    roomsByZone[zone] = rooms.Count;
                }

                var label = $"{theme.ID} seed {seed} (map seed {raidMap.Seed})";
                TestContext.Out.WriteLine($"{label} room distances: {string.Join(" ", distances)}; farthest tile {System.Linq.Enumerable.Max(raidMap.Distance.Values)}");
                TestContext.Out.WriteLine($"{label}: {raidMap.Rooms.Count} rooms, rooms by zone {string.Join("/", roomsByZone)}, NPCs by zone {string.Join("/", npcsOfZone)}");
                TestContext.Out.WriteLine($"{label}: COUNTS scavengers {scavengers}, basic NT {basicNt}, elite NT {eliteNt}, Redacted {redacted}");

                for (var zone = 0; zone < theme.Zones.Count; zone++)
                {
                    // Every zone has a room on every map, whatever its size: later content (the core's generator room)
                    // is placed in one.
                    Assert.That(roomsOfZone.TryGetValue(zone, out var rooms), Is.True, $"{label}: no room in zone {zone} (room distances {string.Join(" ", distances)})");
                    Assert.That(npcsOfZone[zone], Is.GreaterThan(0), $"{label}: no NPC in the {rooms!.Count} rooms of zone {zone}");
                }

                // A core can be entered: both doors of every connector, and every core room walked to.
                var coreProblems = KsRaidTestHelpers.FindCoreAccessProblems(Pair, mapUid);
                Assert.That(coreProblems, Is.Empty, $"{label}:\n{string.Join("\n", coreProblems)}");

                // Every room the power bus lights has a light on it, where the rooms are the module's atlas: upstream's
                // room maps leave some dark.
                var unlitRooms = KsRaidTestHelpers.FindUnlitPoweredRooms(Pair, mapUid);
                if (theme.ID == _atlasTheme.Id)
                    Assert.That(unlitRooms, Is.Empty, $"{label}: rooms in powered zones with no bus-fed light:\n{string.Join("\n", unlitRooms)}");
                else
                    TestContext.Out.WriteLine($"{label}: {unlitRooms.Count} rooms in powered zones with no bus-fed light (upstream room maps)");

                // The Redacted come later, as a response force; scavengers are the bulk; elites stay within their cap.
                Assert.That(redacted, Is.EqualTo(0), $"{label}: Redacted at raid start");
                Assert.That(scavengers, Is.GreaterThan(basicNt + eliteNt), $"{label}: scavengers {scavengers} against NT {basicNt + eliteNt}");
                Assert.That(eliteNt, Is.LessThanOrEqualTo(eliteCap), $"{label}: elite NT");

                // Armed NPCs of opposed factions would shoot each other through the collapse, and a bullet that meets a body
                // being deleted logs an error that is not what this test is about.
                KsRaidTestHelpers.SleepNpcs(Pair, mapUid);

                ruleSystem.ForceEndRaid((ruleUid, rule));
            });

            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raidsToMake.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }
    }
}
