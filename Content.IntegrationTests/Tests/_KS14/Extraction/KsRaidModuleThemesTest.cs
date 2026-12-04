#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Admin;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Response;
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
///         and every zone of the theme has a room (a sector kind only if a sector was drawn as it), and holds NPCs where a
///         room of it has space beyond the safe radius; gate rooms hold none. Each raid has
///         no Redacted yet, more scavengers (standing or yet to arrive) than NanoTrasen paramilitary, and elites within the cap; the response, the
///         decoherence re-localisation and <c>ks_raid_tp</c> find their places. The module's data is not static, so the YAML linter does not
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

    // Seeds for the layout-only run over the sectored themes: more, as each is only a dungeon and a layout.
    private static readonly int[] LayoutSeeds = [11, 12, 13, 14, 15, 16, 17, 18];

    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicksPerDungeon = 20000;

    /// <summary>
    ///     Each sectored theme of the module's rule, generated and laid out from several seeds as a raid attempt is:
    ///         few are discarded (a raid tries the next seed, so a discard costs a whole generation), and every
    ///         insertion's walk to the core is at least the theme's ratio times its straight distance. The discards and
    ///         their reasons are written to the test output.
    /// </summary>
    [Test]
    public async Task SectoredThemesLayOutOverSeeds()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = GetModuleThemes().FindAll(KsRaidLayoutSystem.HasRingZones);
        Assert.That(themes, Is.Not.Empty, "the module has no sectored raid theme");

        var tooOftenDiscarded = new List<string>();
        foreach (var theme in themes)
        {
            var discarded = 0;
            var lines = new List<string>();
            foreach (var seed in LayoutSeeds)
            {
                var label = $"{theme.ID} seed {seed}";
                var (ticks, layoutMilliseconds) = await KsRaidTestHelpers.LayOutTheme(Pair, theme, seed, MaxTicksPerDungeon, (built, failure, raidMap, dungeons) =>
                {
                    if (!built)
                    {
                        discarded++;
                        lines.Add($"{label}: discarded: {failure}");
                        return;
                    }

                    var walk = KsRaidTestHelpers.WalkOver(raidMap.Comp, raidMap.Comp.Connectors.ConvertAll(connector => connector.InnerDoor));
                    var leastRatio = float.MaxValue;
                    foreach (var insertion in raidMap.Comp.InsertionTiles)
                    {
                        var straight = KsRaidTestHelpers.DistanceToBox(insertion, raidMap.Comp.CoreBounds!.Value);
                        Assert.That(walk.TryGetValue(insertion, out var steps), Is.True, $"{label}: insertion {insertion} cannot walk to the core");
                        Assert.That(steps, Is.GreaterThanOrEqualTo(theme.MinCoreWalkRatio * straight),
                            $"{label}: insertion {insertion} walks {steps} to the core, {straight:0.0} away in a straight line");
                        leastRatio = MathF.Min(leastRatio, steps / MathF.Max(straight, 1f));
                    }

                    lines.Add($"{label}: {raidMap.Comp.Rooms.Count} rooms of {System.Linq.Enumerable.Sum(dungeons, dungeon => dungeon.Rooms.Count)}, {raidMap.Comp.Gates.Count} gates, sector zones {string.Join("/", raidMap.Comp.Sectors.ConvertAll(sector => sector.Zone))}, least insertion walk ratio {leastRatio:0.00}");
                });

                lines.Add($"{label}: dungeon {ticks} ticks, layout {layoutMilliseconds:0} ms");
            }

            foreach (var line in lines)
            {
                TestContext.Out.WriteLine(line);
            }

            TestContext.Out.WriteLine($"{theme.ID}: {discarded} of {LayoutSeeds.Length} seeds discarded");

            // Under one in three: a raid then takes under 1.5 generations on average.
            if (discarded * 3 >= LayoutSeeds.Length)
                tooOftenDiscarded.Add($"{theme.ID}: {discarded} of {LayoutSeeds.Length} seeds discarded");
        }

        Assert.That(tooOftenDiscarded, Is.Empty);
    }

    /// <summary>
    ///     The themes the module's own rule draws its raids from, by id.
    /// </summary>
    private List<KsRaidThemePrototype> GetModuleThemes()
    {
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
        return themes;
    }

    [Test]
    public async Task EveryThemeGeneratesAndPopulates()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = GetModuleThemes();
        Assert.That(themes, Is.Not.Empty, "the module has no raid theme");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();
        var factionSystem = Server.System<NpcFactionSystem>();
        var mapSystem = Server.System<SharedMapSystem>();
        var responseSystem = Server.System<KsRaidResponseSystem>();
        var layoutSystem = Server.System<KsRaidLayoutSystem>();
        var adminSystem = Server.System<KsRaidAdminSystem>();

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
                int scavengers = 0, basicNt = 0, eliteNt = 0, redacted = 0, npcsInGates = 0;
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

                    // Gate rooms are passed through, never held.
                    if (room is { Role: KsRaidRoomRole.Gate })
                        npcsInGates++;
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

                var ringZones = KsRaidLayoutSystem.HasRingZones(theme);
                for (var zone = 0; zone < theme.Zones.Count; zone++)
                {
                    // A sector kind no sector was drawn as has no room; every other zone has one on every map, whatever
                    // its size: later content (the core's generator room) is placed in one.
                    if (ringZones && theme.Zones[zone].Ring == KsRaidRing.Outer && !raidMap.Sectors.Exists(sector => sector.Zone == zone))
                        continue;

                    Assert.That(roomsOfZone.TryGetValue(zone, out var rooms), Is.True, $"{label}: no room in zone {zone} (room distances {string.Join(" ", distances)})");
                    Assert.That(npcsOfZone[zone], Is.GreaterThan(0), $"{label}: no NPC in the {rooms!.Count} rooms of zone {zone}");
                }

                Assert.That(npcsInGates, Is.Zero, $"{label}: NPCs in gate rooms");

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

                // Scavengers still to arrive over the raid: a reinforced zone stands only part of its plan at the opening.
                var arriving = 0;
                if (SEntMan.TryGetComponent<KsRaidReinforcementStateComponent>(mapUid, out var reinforcementState))
                {
                    foreach (var group in reinforcementState.Groups.Values)
                    {
                        arriving += group.Target - group.Members.Count;
                    }
                }

                // The Redacted come later, as a response force; scavengers, those yet to arrive included, are the bulk;
                // elites stay within their cap.
                Assert.That(redacted, Is.EqualTo(0), $"{label}: Redacted at raid start");
                Assert.That(scavengers + arriving, Is.GreaterThan(basicNt + eliteNt), $"{label}: scavengers {scavengers} (and {arriving} to arrive) against NT {basicNt + eliteNt}");
                Assert.That(eliteNt, Is.LessThanOrEqualTo(eliteCap), $"{label}: elite NT");

                // The readers of the zones and rooms, on this layout: the response lands its squads outside the core
                // and its gates, decoherence drops the lost into the core, and an admin can be put at every
                // insertion and connector.
                var sites = responseSystem.PickSites(mapUid);
                Assert.That(sites, Is.Not.Empty, $"{label}: no site for the response");
                foreach (var site in sites)
                {
                    var siteRoom = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(site.Anchor));
                    Assert.That(siteRoom?.Role, Is.EqualTo(KsRaidRoomRole.Outer), $"{label}: response site at {site.Anchor}");
                }

                Assert.That(layoutSystem.TryPickRelocationTile((mapUid, raidMap), out var relocation), Is.True, $"{label}: nowhere to re-localise to");
                var relocationTile = mapSystem.TileIndicesFor(gridUid, gridComponent, relocation);
                var relocationRoom = raidMap.Rooms.Find(candidate => candidate.Tiles.Contains(relocationTile));
                Assert.That(relocationRoom?.Zone, Is.EqualTo(raidMap.DeepestZone), $"{label}: re-localised to {relocationTile}");
                if (ringZones)
                    Assert.That(relocationRoom!.Role, Is.EqualTo(KsRaidRoomRole.Core), $"{label}: re-localised to {relocationTile}");

                for (var index = 0; index < raidMap.InsertionTiles.Count; index++)
                {
                    Assert.That(adminSystem.TryGetTeleportDestination((mapUid, raidMap), KsRaidTeleportTarget.Insertion, index, EntityUid.Invalid, out _), Is.True, $"{label}: ks_raid_tp insertion {index}");
                }

                for (var index = 0; index < raidMap.Connectors.Count; index++)
                {
                    Assert.That(adminSystem.TryGetTeleportDestination((mapUid, raidMap), KsRaidTeleportTarget.Connector, index, EntityUid.Invalid, out _), Is.True, $"{label}: ks_raid_tp connector {index}");
                }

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
