#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Admin;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Signs;
using Content.Server._KS14.NPC.Squad;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared._KS14.Extraction.Themes;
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
///         room of it has space beyond the safe radius, unless it lists nobody; gate rooms hold none. Its hazards are
///         only where the theme asks, and turrets come with exactly one console and keep clear of the insertions. Each raid has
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
    ///         few are discarded (a raid tries the next seed, so a discard costs a whole generation), every outer kind is
    ///         in no fewer and no more sectors than it allows, and drawn in some raid over the seeds, and every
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

        var themes = GetModuleThemes().FindAll(theme => theme.HasRingZones());
        Assert.That(themes, Is.Not.Empty, "the module has no sectored raid theme");

        var tooOftenDiscarded = new List<string>();
        var kindsNeverDrawn = new List<string>();
        foreach (var theme in themes)
        {
            var discarded = 0;
            var lines = new List<string>();

            // Raids of this theme with at least one sector of each zone (only outer zones are sector kinds).
            var raidsWithKind = new int[theme.Zones.Count];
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

                    // Each outer kind is in as many sectors as it allows, at least as many as it demands.
                    var sectorsOfKind = new int[theme.Zones.Count];
                    foreach (var sector in raidMap.Comp.Sectors)
                    {
                        sectorsOfKind[sector.Zone]++;
                    }

                    for (var zone = 0; zone < theme.Zones.Count; zone++)
                    {
                        if (theme.Zones[zone].Ring != KsRaidRing.Outer)
                            continue;

                        Assert.That(sectorsOfKind[zone], Is.InRange(theme.Zones[zone].MinSectors, theme.Zones[zone].MaxSectors),
                            $"{label}: {sectorsOfKind[zone]} sectors of zone {zone}");
                        if (sectorsOfKind[zone] > 0)
                            raidsWithKind[zone]++;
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

            // Every kind a sector can be drawn as is drawn in some raid over the seeds.
            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                var kind = theme.Zones[zone];
                if (kind.Ring != KsRaidRing.Outer)
                    continue;

                TestContext.Out.WriteLine($"{theme.ID}: zone {zone} drawn in {raidsWithKind[zone]} of {LayoutSeeds.Length - discarded} raids");
                if (raidsWithKind[zone] == 0 && (kind.MinSectors > 0 || kind.SectorWeight > 0f && kind.MaxSectors > 0))
                    kindsNeverDrawn.Add($"{theme.ID}: zone {zone} drawn in no raid of {LayoutSeeds.Length - discarded}");
            }

            // Under one in three: a raid then takes under 1.5 generations on average.
            if (discarded * 3 >= LayoutSeeds.Length)
                tooOftenDiscarded.Add($"{theme.ID}: {discarded} of {LayoutSeeds.Length} seeds discarded");
        }

        Assert.Multiple(() =>
        {
            Assert.That(tooOftenDiscarded, Is.Empty);
            Assert.That(kindsNeverDrawn, Is.Empty);
        });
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

    /// <summary>
    ///     The hazards of one raid: where there are turrets there is exactly one control console, the one they answer to,
    ///         and no turret stands within its zone's clearance of an insertion or extraction; nothing is placed in a
    ///         zone that does not ask for it. The counts are written to the test output.
    /// </summary>
    private void CheckHazards(KsRaidThemePrototype theme, Entity<KsRaidMapComponent> raidMap, string label)
    {
        SEntMan.TryGetComponent<KsRaidHazardComponent>(raidMap.Owner, out var hazardComponent);
        var turrets = hazardComponent?.Turrets ?? new List<EntityUid>();
        var tripwires = hazardComponent?.Tripwires.Count ?? 0;
        var hotRooms = hazardComponent?.HotRooms ?? new List<int>();
        var breaches = hazardComponent?.Breaches ?? new List<KsRaidBreach>();
        TestContext.Out.WriteLine($"{label}: HAZARDS turrets {turrets.Count}, tripwires {tripwires}, hot rooms {hotRooms.Count}, breaches {breaches.Count} ({breaches.FindAll(breach => breach.Kind == KsRaidBreachKind.Island).Count} islands)");

        var transformSystem = Server.System<SharedTransformSystem>();
        var mapSystem = Server.System<SharedMapSystem>();
        var gridComponent = SEntMan.GetComponent<MapGridComponent>(raidMap.Comp.GridUid);

        // Hot rooms and breaches only in zones that ask for them.
        foreach (var roomIndex in hotRooms)
        {
            Assert.That(theme.Zones[raidMap.Comp.Rooms[roomIndex].Zone].HotRooms, Is.Not.Null, $"{label}: hot room {roomIndex} in a zone without hot rooms");
        }

        foreach (var breach in breaches)
        {
            Assert.That(theme.Zones[raidMap.Comp.Rooms[breach.Room].Zone].Breaches, Is.Not.Null, $"{label}: breach in room {breach.Room}, in a zone without breaches");
        }

        // Every hot room and breached room, and the turrets, have the signs the theme gives them, near where they
        // stand for: the tiles of every sign on the map, by prototype.
        var signTiles = new Dictionary<string, List<Vector2i>>();
        var signQuery = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (signQuery.MoveNext(out var signUid, out var signMetaData, out var signTransform))
        {
            if (signTransform.MapUid != raidMap.Owner || signMetaData.EntityPrototype is not { } signPrototype)
                continue;

            if (!signTiles.TryGetValue(signPrototype.ID, out var list))
                signTiles[signPrototype.ID] = list = new List<Vector2i>();

            list.Add(mapSystem.TileIndicesFor(raidMap.Comp.GridUid, gridComponent, transformSystem.GetMoverCoordinates(signUid)));
        }

        // The doors on the map.
        var doorTiles = new List<Vector2i>();
        var doorQuery = SEntMan.AllEntityQueryEnumerator<Content.Shared.Doors.Components.DoorComponent, TransformComponent>();
        while (doorQuery.MoveNext(out _, out var doorTransform))
        {
            if (doorTransform.MapUid == raidMap.Owner && doorTransform.Anchored)
                doorTiles.Add(mapSystem.TileIndicesFor(raidMap.Comp.GridUid, gridComponent, doorTransform.Coordinates));
        }

        // A sign hangs within its reach of the door it is for: along the approach, then to its side, or across it.
        var signDistance = 2 * KsRaidWallSignSystem.SignReach;
        bool HasSignNear(EntProtoId? sign, Vector2i door)
        {
            if (sign is not { } signId || !signTiles.TryGetValue(signId, out var tilesOfSign))
                return false;

            return tilesOfSign.Exists(tile => (tile - door).Length <= signDistance);
        }

        // Every door beside the room's tiles has a sign near it. None may be skipped: every door the themes make has a
        //   wall within reach, so a door left unsigned is a placement that gave up, not a door with nowhere to hang one.
        void CheckRoomDoors(EntProtoId sign, KsRaidRoom room, string what)
        {
            var roomTiles = new HashSet<Vector2i>(room.Tiles);
            foreach (var door in doorTiles)
            {
                if (roomTiles.Contains(door + new Vector2i(1, 0)) || roomTiles.Contains(door + new Vector2i(-1, 0))
                    || roomTiles.Contains(door + new Vector2i(0, 1)) || roomTiles.Contains(door + new Vector2i(0, -1)))
                {
                    Assert.That(HasSignNear(sign, door), Is.True, $"{label}: no {sign} by the door {door} of {what} {room.Bounds}");
                }
            }
        }

        foreach (var roomIndex in hotRooms)
        {
            var room = raidMap.Comp.Rooms[roomIndex];
            if (theme.Zones[room.Zone].HotRooms!.DoorSign is { } doorSign)
                CheckRoomDoors(doorSign, room, $"hot room {roomIndex}");
        }

        foreach (var breach in breaches)
        {
            var room = raidMap.Comp.Rooms[breach.Room];
            if (theme.Zones[room.Zone].Breaches!.DoorSign is { } doorSign)
                CheckRoomDoors(doorSign, room, $"breached room {breach.Room}");
        }

        if (turrets.Count != 0 && theme.TurretControl is { } turretControl)
        {
            var controlRoom = raidMap.Comp.Rooms[hazardComponent!.ControlRoom];
            if (turretControl.RoomSign is { } roomSign)
                CheckRoomDoors(roomSign, controlRoom, "the control room");

            if (turretControl.DirectionSign is { } directionSign)
            {
                foreach (var gate in raidMap.Comp.Gates)
                {
                    if (gate.Bulkhead < 0)
                        Assert.That(HasSignNear(directionSign, gate.DoorB), Is.True, $"{label}: no {directionSign} at the belt door {gate.DoorB} of a gate");
                }
            }

            // Every belt gate onto a turret sector is warned of.
            if (turretControl.WarningSign is { } warningSign)
            {
                foreach (var gate in raidMap.Comp.Gates)
                {
                    if (gate.Bulkhead < 0 && gate.Sector >= 0 && theme.Zones[raidMap.Comp.Sectors[gate.Sector].Zone].Turrets != null)
                        Assert.That(HasSignNear(warningSign, gate.DoorA), Is.True, $"{label}: no {warningSign} at the outer door {gate.DoorA} of a gate onto turrets");
                }
            }
        }

        var themeSigns = new List<EntProtoId?> { theme.TurretControl?.WarningSign, theme.TurretControl?.DirectionSign, theme.TurretControl?.RoomSign };
        foreach (var zone in theme.Zones)
        {
            themeSigns.Add(zone.HotRooms?.DoorSign);
            themeSigns.Add(zone.Breaches?.DoorSign);
        }

        var signCounts = new List<string>();
        foreach (var sign in themeSigns)
        {
            if (sign is { } signId && !signCounts.Exists(line => line.StartsWith($"{signId.Id} ")))
                signCounts.Add($"{signId.Id} {signTiles.GetValueOrDefault(signId.Id)?.Count ?? 0}");
        }

        TestContext.Out.WriteLine($"{label}: SIGNS {string.Join(", ", signCounts)}");

        // The consoles on the map, by the theme's console prototype.
        var consoles = new List<EntityUid>();
        var consoleQuery = SEntMan.AllEntityQueryEnumerator<KsRaidTurretConsoleComponent, MetaDataComponent, TransformComponent>();
        while (consoleQuery.MoveNext(out var consoleUid, out _, out var metaDataComponent, out var consoleTransform))
        {
            if (consoleTransform.MapUid == raidMap.Owner && metaDataComponent.EntityPrototype?.ID == theme.TurretControl?.Console.Id)
                consoles.Add(consoleUid);
        }

        if (turrets.Count == 0)
        {
            Assert.That(consoles, Is.Empty, $"{label}: a turret console and no turrets");
            return;
        }

        Assert.That(theme.TurretControl, Is.Not.Null, $"{label}: turrets and no turret control in the theme");
        Assert.That(consoles, Has.Count.EqualTo(1), $"{label}: turret consoles");
        Assert.That(hazardComponent!.Console, Is.EqualTo(consoles[0]), $"{label}: the map's console");

        var zoneOfTile = Server.System<KsRaidTileSystem>().GetZoneOfTiles(raidMap.Comp, (raidMap.Comp.GridUid, gridComponent));
        foreach (var turretUid in turrets)
        {
            // One already shot apart in the opening ticks is no longer anybody's problem.
            if (!SEntMan.TryGetComponent<KsRaidTurretComponent>(turretUid, out var turretComponent))
                continue;

            Assert.That(turretComponent.Console, Is.EqualTo(consoles[0]), $"{label}: turret {turretUid} answers to another console");

            var tile = mapSystem.TileIndicesFor(raidMap.Comp.GridUid, gridComponent, transformSystem.GetMoverCoordinates(turretUid));
            Assert.That(zoneOfTile.TryGetValue(tile, out var zone), Is.True, $"{label}: turret at {tile}, in no zone");
            var settings = theme.Zones[zone].Turrets;
            Assert.That(settings, Is.Not.Null, $"{label}: turret at {tile} in zone {zone}, which has no turrets");

            foreach (var fixture in System.Linq.Enumerable.Concat(raidMap.Comp.InsertionTiles, raidMap.Comp.ExtractionTiles))
            {
                var distance = (tile - fixture).Length;
                Assert.That(distance, Is.GreaterThan(settings!.Clearance), $"{label}: turret at {tile} is {distance:0.0} from {fixture}");
            }
        }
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

            // Counted here rather than by the helper, for the output: generation and population, sliced across ticks.
            var generationTicks = 0;
            var generationCapTicks = KsRaidTestHelpers.SecondsToTicks(Pair, GenerationCapSeconds);
            while (KsRaidTestHelpers.GetPhase(Pair, ruleUid) != KsRaidPhase.Active && generationTicks < generationCapTicks)
            {
                await Pair.RunTicksSync(1);
                generationTicks++;
            }

            Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Active),
                $"the raid of {theme.ID} from seed {seed} was not made in {GenerationCapSeconds} s");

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

                    // A turret takes the garrison's side, but is a hazard, counted below, not one of the people.
                    if (SEntMan.HasComponent<KsRaidTurretComponent>(uid))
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
                TestContext.Out.WriteLine($"{label}: COUNTS scavengers {scavengers}, basic NT {basicNt}, elite NT {eliteNt}, Redacted {redacted}, generation {generationTicks} ticks, sector zones {string.Join("/", raidMap.Sectors.ConvertAll(sector => sector.Zone))}");

                var ringZones = theme.HasRingZones();
                for (var zone = 0; zone < theme.Zones.Count; zone++)
                {
                    // A sector kind no sector was drawn as has no room; every other zone has one on every map, whatever
                    // its size: later content (the core's generator room) is placed in one.
                    if (ringZones && theme.Zones[zone].Ring == KsRaidRing.Outer && !raidMap.Sectors.Exists(sector => sector.Zone == zone))
                        continue;

                    Assert.That(roomsOfZone.TryGetValue(zone, out var rooms), Is.True, $"{label}: no room in zone {zone} (room distances {string.Join(" ", distances)})");

                    // A zone that lists nobody holds nobody.
                    if (theme.Zones[zone].Npcs.Count != 0)
                        Assert.That(npcsOfZone[zone], Is.GreaterThan(0), $"{label}: no NPC in the {rooms!.Count} rooms of zone {zone}");
                }

                Assert.That(npcsInGates, Is.Zero, $"{label}: NPCs in gate rooms");

                CheckHazards(theme, (mapUid, raidMap), label);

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
