#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Doors.Components;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the module's themes, generated through the real job from several seeds. Each that asks for special rooms
///         and places turrets has the room exactly once, its console is the raid's and works every turret, and nothing
///         the raid adds stands in it or on its door; each that hangs hazard lights has them on the bus. Writes each
///         seed's attempts to the output. Ignored without the module.
/// </summary>
[TestFixture]
public sealed class KsRaidModuleSpecialRoomTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    // Fixed, so a failure is the same failure on every run; far apart, as a failed attempt tries the next seed.
    private static readonly int[] Seeds = [1000, 2000, 3000, 4000, 5000];

    private static readonly Regex AtlasPrototype = new(@"^- proto: (\S+)$", RegexOptions.Multiline);

    private List<KsRaidThemePrototype> GetModuleThemes(out EntProtoId extractionPoint)
    {
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var moduleRule, SEntMan.ComponentFactory), Is.True);
        Assert.That(moduleRule!.ExtractionPoint, Is.Not.Null, "the module's rule names its extraction point");
        extractionPoint = moduleRule.ExtractionPoint!.Value;

        var themes = moduleRule.Raids.SelectMany(raid => raid.Themes).Distinct().Select(themeId => SProtoMan.Index(themeId)).ToList();
        themes.Sort((first, second) => string.CompareOrdinal(first.ID, second.ID));
        return themes;
    }

    /// <summary>
    ///     What the special room's own atlas holds: what the room may have in it.
    /// </summary>
    private HashSet<string> GetAtlasPrototypes(DungeonRoomPrototype room)
    {
        var text = Server.ResolveDependency<IResourceManager>().ContentFileReadAllText(room.AtlasPath);
        return AtlasPrototype.Matches(text).Select(match => match.Groups[1].Value).ToHashSet();
    }

    [Test]
    public async Task TestLiveSpecialRoomsAndHazardLights()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = GetModuleThemes(out var extractionPoint);
        foreach (var theme in themes)
        {
            var withRoom = 0;
            foreach (var seed in Seeds)
            {
                var job = await KsRaidGoldenGeneration.RunJob(Pair, theme, extractionPoint, seed);
                Assert.That(job.Result, Is.Not.Null, $"{theme.ID} seed {seed}: the raid was generated");
                var mapUid = job.Result!.Value;

                await Server.WaitAssertion(() =>
                {
                    var raidMap = SComp<KsRaidMapComponent>(mapUid);
                    var turrets = SEntMan.TryGetComponent<KsRaidHazardComponent>(mapUid, out var hazard) ? hazard.Turrets.Count : 0;
                    TestContext.Out.WriteLine($"{theme.ID} seed {seed}: attempts {raidMap.Attempts}, turrets {turrets}, special rooms {raidMap.SpecialRooms.Count}");

                    AssertHazardLightsOnTheBus(theme, seed, mapUid, raidMap);
                    if (turrets == 0 || theme.SpecialRooms.Count == 0)
                        return;

                    withRoom++;
                    AssertControlRoom(theme, seed, raidMap, hazard!);
                });

                await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
            }

            TestContext.Out.WriteLine($"{theme.ID}: {withRoom} of {Seeds.Length} raids had turrets and a control room");
        }

        // The control room is switched off in the module's data until the breach door signs it upsets are sorted out
        // (see the handover); the room checks above then run for no theme.
        if (!themes.Exists(theme => theme.SpecialRooms.Count > 0))
            TestContext.Out.WriteLine("no module theme asks for a special room: only the hazard lights were checked");
    }

    private void AssertHazardLightsOnTheBus(KsRaidThemePrototype theme, int seed, EntityUid mapUid, KsRaidMapComponent raidMap)
    {
        if (theme.Power?.HazardLight is not { } hazardLight)
            return;

        // The plant always gets one: the theme's power is on every raid.
        var lights = 0;
        var query = SEntMan.AllEntityQueryEnumerator<KsPowerBusLoadComponent, MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && metaDataComponent.EntityPrototype?.ID == hazardLight.Id)
                lights++;
        }

        Assert.That(lights, Is.GreaterThan(0), $"{theme.ID} seed {seed}: hazard lights {hazardLight} stand on the bus of grid {raidMap.GridUid}");
    }

    private void AssertControlRoom(KsRaidThemePrototype theme, int seed, KsRaidMapComponent raidMap, KsRaidHazardComponent hazard)
    {
        var label = $"{theme.ID} seed {seed}";
        // The theme's own, a power room for the belt and each sector if its grid asks for them, and the exits that are rooms.
        var powerRooms = theme.Power?.Grid?.PowerRoom != null ? raidMap.Sectors.Count + 1 : 0;
        var exitRooms = raidMap.RoomExitCount + raidMap.RetiredExitRooms.Count;
        Assert.That(raidMap.SpecialRooms, Has.Count.EqualTo(theme.SpecialRooms.Count + powerRooms + exitRooms), $"{label}: every special room is there");

        foreach (var specialRoom in theme.SpecialRooms)
        {
            var rooms = Enumerable.Range(0, raidMap.Rooms.Count).Where(index => raidMap.Rooms[index].Template == specialRoom.Room).ToList();
            Assert.That(rooms, Has.Count.EqualTo(1), $"{label}: exactly one {specialRoom.Room}");
            AssertNothingAdded(label, raidMap, rooms[0], GetAtlasPrototypes(SProtoMan.Index(specialRoom.Room)));
        }

        Assert.That(hazard.Console, Is.Not.Null, $"{label}: the raid has a console");
        Assert.That(raidMap.SpecialRooms, Does.Contain(hazard.ControlRoom), $"{label}: the control room is a special room");
        Assert.That(SComp<KsRaidTurretConsoleComponent>(hazard.Console!.Value).Turrets, Is.EquivalentTo(hazard.Turrets), $"{label}: linked to every turret");

        var consoles = 0;
        var query = SEntMan.AllEntityQueryEnumerator<KsRaidTurretConsoleComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == raidMap.GridUid)
                consoles++;
        }

        Assert.That(consoles, Is.EqualTo(1), $"{label}: one console on the map");
    }

    /// <summary>
    ///     Nothing stands on the room's tiles or its door but what its atlas holds, doors and cable.
    /// </summary>
    private void AssertNothingAdded(string label, KsRaidMapComponent raidMap, int roomIndex, HashSet<string> allowed)
    {
        var room = raidMap.Rooms[roomIndex];
        var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(grid);
        var area = new Box2i(room.Bounds.BottomLeft - Vector2i.One, room.Bounds.TopRight + Vector2i.One);

        var added = new List<string>();
        var query = SEntMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var transformComponent, out var metaDataComponent))
        {
            if (transformComponent.ParentUid != grid.Owner || metaDataComponent.EntityPrototype is not { } prototype)
                continue;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            var inside = tile.X >= room.Bounds.Left && tile.X <= room.Bounds.Right && tile.Y >= room.Bounds.Bottom && tile.Y <= room.Bounds.Top;
            var onDoor = (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Door) != 0
                         && tile.X >= area.Left && tile.X <= area.Right && tile.Y >= area.Bottom && tile.Y <= area.Top;
            if (!inside && !onDoor
                || allowed.Contains(prototype.ID)
                // A room template's own map-init effects are the prefab's, not the raid's placement. SnowyLabs'
                //     AnomalyIce scatters IceCrust up to four tiles and can cross a wall into a neighbouring room.
                || prototype.ID == "IceCrust"
                || SEntMan.HasComponent<DoorComponent>(uid)
                || SEntMan.HasComponent<CableComponent>(uid))
            {
                continue;
            }

            added.Add($"{prototype.ID} at {tile}");
        }

        Assert.That(added, Is.Empty, $"{label}: the raid added to the control room at {room.Bounds}");
    }
}
