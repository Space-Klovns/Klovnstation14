#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.Physics;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Content: the turret control room of the special-rooms atlas (<c>Tools/_KS14/Extraction/special_rooms.ascii</c>, a
///         placeholder the owner remaps by hand). Whatever the mapper draws, the room must keep what a raid relies on:
///         its prototype loads, exactly one turret console stands in its rect, the tile behind its one south door is free
///         floor, the raid adds nothing to it, and its rules accept that door at turn 0 and nothing else.
/// </summary>
[TestFixture]
public sealed class KsRaidSpecialRoomsTest : GameTest
{
    private readonly ProtoId<DungeonRoomPrototype> _controlRoom = "KsRaidTurretControlRoom";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private DungeonRoomPrototype Room => SProtoMan.Index(_controlRoom);

    [Test]
    public void ControlRoomDeclaresOneSouthDoorAndNoRaidFill()
    {
        var room = Room;
        Assert.That(room.KsDoors, Is.Not.Null, "the room declares its doors");
        Assert.That(room.KsDoors!.Select(door => door.Side), Is.EqualTo(new[] { Direction.South }), "exactly one door, on the south side");
        Assert.That(room.KsDoors![0].Offset, Is.InRange(0, room.Size.X - 1), "the door is on the room's south edge");

        Assert.That(room.KsFill, Is.Not.Null, "the raid fill is declared");
        Assert.That(room.KsFill!.Npcs || room.KsFill.Loot || room.KsFill.Lights || room.KsFill.Hazards || room.KsFill.Points, Is.False,
            "the raid places nothing in the room");
    }

    [Test]
    public void ControlRoomRulesAcceptOnlyItsOwnDoor()
    {
        var room = Room;
        var door = room.KsDoors![0];
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { door }), Is.True, "its own door at turn 0");
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { new KsConnectorDoor { Side = Direction.North, Offset = door.Offset } }), Is.False, "a door on another side");
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { new KsConnectorDoor { Side = door.Side, Offset = door.Offset + 1 } }), Is.False, "a door on another tile");
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { door, new KsConnectorDoor { Side = Direction.East, Offset = 1 } }), Is.False, "a second door");
    }

    [Test]
    public async Task ControlRoomHoldsOneConsoleAndFloorBehindItsDoor()
    {
        var room = Room;
        var bounds = new Box2i(room.Offset, room.Offset + room.Size);
        bool Inside(Vector2i tile) => tile.X >= bounds.Left && tile.X < bounds.Right && tile.Y >= bounds.Bottom && tile.Y < bounds.Top;

        var consoles = new List<Vector2i>();
        var blockedTiles = new HashSet<Vector2i>();
        var floorTiles = new HashSet<Vector2i>();
        await Server.WaitPost(() =>
        {
            var options = DeserializationOptions.Default with { InitializeMaps = false };
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadMap(room.AtlasPath, out _, out var grids, options), "the atlas should load");
            var grid = grids!.First();
            var mapSystem = SEntMan.System<SharedMapSystem>();

            foreach (var tileRef in mapSystem.GetAllTiles(grid.Owner, grid.Comp))
            {
                if (Inside(tileRef.GridIndices))
                    floorTiles.Add(tileRef.GridIndices);
            }

            var query = SEntMan.AllEntityQueryEnumerator<TransformComponent>();
            while (query.MoveNext(out var uid, out var transformComponent))
            {
                if (transformComponent.GridUid != grid.Owner)
                    continue;

                var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
                if (!Inside(tile))
                    continue;

                if (SEntMan.HasComponent<KsRaidTurretConsoleComponent>(uid))
                    consoles.Add(tile);

                if (SEntMan.TryGetComponent<PhysicsComponent>(uid, out var physicsComponent)
                    && physicsComponent.CanCollide
                    && physicsComponent.Hard
                    && (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0)
                {
                    blockedTiles.Add(tile);
                }
            }
        });

        Assert.That(consoles, Has.Count.EqualTo(1), "exactly one turret console stands in the room's rect");
        Assert.That(floorTiles, Does.Contain(consoles[0]), "the console is on a tile of the room");

        foreach (var door in room.KsDoors!)
        {
            Assert.That(door.Side, Is.EqualTo(Direction.South), "this test reads south doors only");
            var behindDoor = room.Offset + new Vector2i(door.Offset, 0);
            Assert.That(floorTiles, Does.Contain(behindDoor), $"the tile behind the door at {door.Offset} has floor");
            Assert.That(blockedTiles, Does.Not.Contain(behindDoor), $"the tile behind the door at {door.Offset} is free of anything solid");
        }
    }
}
