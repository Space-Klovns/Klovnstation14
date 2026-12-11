#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Doors.Components;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The district power rooms of the live themes: one in the belt and one in each sector, each with the whole of its
///         district's strip in it and one door.
/// </summary>
public sealed partial class KsRaidLiveFeaturesTest
{
    /// <summary>
    ///     Asserts every district but the core's has exactly one power room, the whole strip inside it and one door; the
    ///         template itself has one door, on its south side. Nothing if the theme has no power room.
    /// </summary>
    private void CheckPowerRooms(KsRaidThemePrototype theme, EntityUid mapUid, string label)
    {
        if (theme.Power?.Grid?.PowerRoom is not { } powerRoomId)
            return;

        var template = SProtoMan.Index(powerRoomId);
        Assert.That(template.KsDoors, Is.Not.Null.And.Count.EqualTo(1), $"{label}: the power room template's doors");
        Assert.That(template.KsDoors![0].Side, Is.EqualTo(Direction.South), $"{label}: the template's door is on its south side as drawn");

        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(mapUid);
        var powerRooms = Enumerable.Range(0, raidMap.Rooms.Count).Where(index => raidMap.Rooms[index].Template == powerRoomId).ToList();
        var outerStrips = gridComponent.Strips.Values.Where(strip => strip.District != KsRaidDistricts.Core).ToList();
        Assert.That(powerRooms, Has.Count.EqualTo(outerStrips.Count), $"{label}: one power room per district but the core's");
        Assert.That(outerStrips.Select(strip => strip.Room), Is.EquivalentTo(powerRooms), $"{label}: every power room holds exactly one district's strip");

        foreach (var strip in outerStrips)
        {
            var name = $"{label}: the {KsRaidDistricts.GetName(strip.District)}'s power room";
            var room = new HashSet<Vector2i>(raidMap.Rooms[strip.Room].Tiles);
            Assert.That(strip.Tiles, Is.All.Matches<Vector2i>(room.Contains), $"{name} holds its strip's tiles");
            Assert.That(strip.LeadTile, Is.Not.Null, $"{name} has the lead tile");
            Assert.That(room, Does.Contain(strip.LeadTile!.Value), $"{name} holds the lead tile");
            Assert.That(room, Does.Contain(strip.JoinTile!.Value), $"{name} holds the join tile");
            foreach (var machine in new[] { strip.Substation, strip.Apc, strip.Relay })
            {
                Assert.That(room, Does.Contain(TileOf(machine)), $"{name} holds {SEntMan.ToPrettyString(machine)}");
            }

            Assert.That(CountDoors(room, strip.Apc), Is.EqualTo(1), $"{name} has one door");
        }
    }

    private Vector2i TileOf(EntityUid uid)
    {
        var transform = SEntMan.GetComponent<TransformComponent>(uid);
        var coordinates = transform.Coordinates;
        var gridUid = transform.GridUid!.Value;
        return Server.System<SharedMapSystem>().TileIndicesFor(gridUid, SComp<MapGridComponent>(gridUid), coordinates);
    }

    /// <summary>
    ///     The doors on the tiles just outside a room's, anchored on the grid of <paramref name="onGrid"/>.
    /// </summary>
    private int CountDoors(HashSet<Vector2i> room, EntityUid onGrid)
    {
        var gridUid = SEntMan.GetComponent<TransformComponent>(onGrid).GridUid!.Value;
        var grid = SComp<MapGridComponent>(gridUid);
        var mapSystem = Server.System<SharedMapSystem>();
        var outside = room.SelectMany(tile => KsRaidTileSystem.Neighbours.Select(offset => tile + offset)).Where(tile => !room.Contains(tile)).ToHashSet();
        return outside.Count(tile => mapSystem.GetAnchoredEntities(gridUid, grid, tile).Any(anchored => SEntMan.HasComponent<DoorComponent>(anchored)));
    }
}
