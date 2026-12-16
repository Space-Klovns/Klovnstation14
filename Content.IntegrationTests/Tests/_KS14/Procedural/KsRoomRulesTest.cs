#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural.DungeonJob;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     The rules a room's prototype can carry (<see cref="KsRoomRules"/>, mechanism test on its own rooms): a room
///         with one door on the south side accepts only that door, turned with the room; too many doors, a door on a
///         forbidden side and a forbidden turn refuse; a room with no rules accepts everything; and the door geometry
///         agrees with how the dungeon job turns a door.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRoomRules))]
public sealed class KsRoomRulesTest : GameTest
{
    private readonly ProtoId<DungeonRoomPrototype> _controlRoom = "KsTestRoomRulesControl";
    private readonly ProtoId<DungeonRoomPrototype> _sidesRoom = "KsTestRoomRulesSides";
    private readonly ProtoId<DungeonRoomPrototype> _turnsRoom = "KsTestRoomRulesTurns";
    private readonly ProtoId<DungeonRoomPrototype> _plainRoom = "KsTestRoomRulesPlain";
    private readonly ProtoId<DungeonRoomPrototype> _plainTallRoom = "KsTestRoomRulesPlainTall";
    private readonly ProtoId<DungeonRoomPrototype> _fixedSquareRoom = "KsTestRoomRulesFixedSquare";
    private readonly ProtoId<DungeonRoomPrototype> _plainUprightRoom = "KsTestRoomRulesPlainUpright";

    // A belt pack's size and its square rect at the left end (as KsBeltArea0), and a square rect clear of both ends.
    private static readonly Vector2i BeltPackSize = new(17, 7);
    private static readonly Box2i BeltLeftRect = new(0, 0, 7, 7);
    private static readonly Box2i BeltMiddleRect = new(5, 0, 12, 7);

    [TestPrototypes]
    private const string Prototypes = @"
# One door, on the south side, third tile from the left; fill switched off for the raid.
- type: dungeonRoom
  id: KsTestRoomRulesControl
  size: 6,4
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0
  ksDoors:
  - side: South
    offset: 2
  ksFill:
    npcs: false
    hazards: false

# Any number up to two doors, on the north or east side only.
- type: dungeonRoom
  id: KsTestRoomRulesSides
  size: 6,4
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0
  ksDoorSides: [ North, East ]
  ksMaxDoors: 2

- type: dungeonRoom
  id: KsTestRoomRulesTurns
  size: 6,4
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0
  ksTurns: [ 0, 2 ]

- type: dungeonRoom
  id: KsTestRoomRulesPlain
  size: 6,4
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0

# The plain room turned a quarter: its size, for the door maths.
- type: dungeonRoom
  id: KsTestRoomRulesPlainTall
  size: 4,6
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0

# Square, one door on the south side one tile from the left: no turn puts it where another does.
- type: dungeonRoom
  id: KsTestRoomRulesFixedSquare
  size: 7,7
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,34
  ksDoors:
  - side: South
    offset: 1

- type: dungeonRoom
  id: KsTestRoomRulesPlainUpright
  size: 5,7
  atlas: /Maps/_KS14/Extraction/Dungeon/core_generic.yml
  offset: 0,0
";

    private static KsConnectorDoor Door(Direction side, int offset)
    {
        return new KsConnectorDoor { Side = side, Offset = offset };
    }

    private DungeonRoomPrototype Room(ProtoId<DungeonRoomPrototype> id)
    {
        return SProtoMan.Index(id);
    }

    [Test]
    public void TheDataIsReadFromYaml()
    {
        var control = Room(_controlRoom);
        Assert.That(control.KsDoors, Has.Count.EqualTo(1));
        Assert.That(control.KsFill, Is.Not.Null);
        Assert.That(control.KsFill!.Npcs, Is.False);
        Assert.That(control.KsFill.Loot, Is.True, "a part not named stays on");
        Assert.That(Room(_sidesRoom).KsDoorSides, Is.EquivalentTo(new[] { Direction.North, Direction.East }));
        Assert.That(Room(_sidesRoom).KsMaxDoors, Is.EqualTo(2));
        Assert.That(Room(_turnsRoom).KsTurns, Is.EquivalentTo(new[] { 0, 2 }));
        Assert.That(Room(_plainRoom).KsDoors, Is.Null);
        Assert.That(Room(_plainRoom).KsFill, Is.Null);
    }

    // The one south door at offset 2 of a 6 by 4 room, as it stands after each turn.
    [TestCase(0, Direction.South, 2)]
    [TestCase(1, Direction.East, 2)]
    [TestCase(2, Direction.North, 3)]
    [TestCase(3, Direction.West, 3)]
    public void TheOneDoorTurnsWithTheRoom(int turn, Direction side, int offset)
    {
        var room = Room(_controlRoom);
        Assert.That(KsRoomRules.Satisfies(room, turn, new[] { Door(side, offset) }), Is.True);

        // The same door where it was drawn, for every turn but the first, is not the room's door any more.
        if (turn != 0)
            Assert.That(KsRoomRules.Satisfies(room, turn, new[] { Door(Direction.South, 2) }), Is.False);
    }

    [Test]
    public void ExactDoorsAreExact()
    {
        var room = Room(_controlRoom);
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { Door(Direction.South, 3) }), Is.False, "wrong tile");
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { Door(Direction.North, 2) }), Is.False, "wrong side");
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { Door(Direction.South, 2), Door(Direction.North, 1) }), Is.False, "a second door");
        Assert.That(KsRoomRules.Satisfies(room, 0, new List<KsConnectorDoor>()), Is.False, "no door at all");
    }

    [TestCase(0, Direction.North, true)]
    [TestCase(0, Direction.East, true)]
    [TestCase(0, Direction.South, false)]
    [TestCase(0, Direction.West, false)]
    // Turned a quarter anticlockwise, the drawn north side is the west one and the east side the north one.
    [TestCase(1, Direction.West, true)]
    [TestCase(1, Direction.North, true)]
    [TestCase(1, Direction.East, false)]
    [TestCase(1, Direction.South, false)]
    public void ADoorOnAForbiddenSideIsRefused(int turn, Direction side, bool expected)
    {
        Assert.That(KsRoomRules.Satisfies(Room(_sidesRoom), turn, new[] { Door(side, 1) }), Is.EqualTo(expected));
    }

    [Test]
    public void TooManyDoorsAreRefused()
    {
        var room = Room(_sidesRoom);
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { Door(Direction.North, 0), Door(Direction.North, 3) }), Is.True);
        Assert.That(KsRoomRules.Satisfies(room, 0, new[] { Door(Direction.North, 0), Door(Direction.North, 3), Door(Direction.East, 1) }), Is.False);
        Assert.That(KsRoomRules.Satisfies(room, 0, new List<KsConnectorDoor>()), Is.True, "no door breaks neither rule");
    }

    [TestCase(0, true)]
    [TestCase(1, false)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    [TestCase(4, true)]
    [TestCase(-2, true)]
    public void OnlyTheListedTurnsAreAllowed(int turn, bool expected)
    {
        Assert.That(KsRoomRules.Satisfies(Room(_turnsRoom), turn, new List<KsConnectorDoor>()), Is.EqualTo(expected));
    }

    [Test]
    public void ARoomWithNoRulesAcceptsEverything()
    {
        var room = Room(_plainRoom);
        var many = new[] { Door(Direction.North, 0), Door(Direction.South, 1), Door(Direction.East, 2), Door(Direction.West, 3), Door(Direction.North, 5) };
        for (var turn = 0; turn < 4; turn++)
        {
            Assert.That(KsRoomRules.Satisfies(room, turn, many), Is.True);
            Assert.That(KsRoomRules.Satisfies(room, turn, new List<KsConnectorDoor>()), Is.True);
        }
    }

    /// <summary>
    ///     The turned door is the tile the dungeon job's own door maths finds when it turns the room about its centre:
    ///         what the rules say is where the doors really land.
    /// </summary>
    [Test]
    public void TurnedDoorsLandWhereTheDungeonJobPutsThem()
    {
        var room = Room(_plainRoom);
        var doors = new[]
        {
            Door(Direction.South, 0), Door(Direction.South, 4), Door(Direction.North, 1), Door(Direction.North, 5),
            Door(Direction.West, 0), Door(Direction.West, 3), Door(Direction.East, 1), Door(Direction.East, 2),
        };

        for (var turn = 0; turn < 4; turn++)
        {
            var transform = Matrix3Helpers.CreateTransform(Vector2.Zero, new Angle(turn * System.Math.PI / 2));
            var turnedRoom = turn % 2 == 0 ? room : Room(_plainTallRoom);
            foreach (var door in doors)
            {
                var expected = DungeonJob.KsConnectorTile(room, door, transform, beyondEdge: true);
                var turned = KsRoomRules.TurnDoor(door, room.Size, turn);
                var actual = DungeonJob.KsConnectorTile(turnedRoom, turned, Matrix3x2.Identity, beyondEdge: true);
                Assert.That(actual, Is.EqualTo(expected), $"{door.Side} {door.Offset} turned {turn}: became {turned.Side} {turned.Offset}");
            }
        }
    }

    /// <summary>
    ///     A room with a fixed door fits a pack rect only turned so the door opens outside the pack, where corridors
    ///         run; turned so it opens onto the rest of the pack, it does not.
    /// </summary>
    [Test]
    public void FixedDoorFacesOutOfPack()
    {
        var room = Room(_fixedSquareRoom);
        var door = room.KsDoors![0];

        // Clear of the pack's ends, only the long sides face out: the door drawn south (turn 0) or turned to the north.
        Assert.That(KsRoomRules.FitsInPack(room, BeltMiddleRect, BeltPackSize), Is.EqualTo(new[] { 0, 2 }));

        // At the pack's left end the west side faces out too; the east one, onto the next room, never does.
        var leftTurns = KsRoomRules.FitsInPack(room, BeltLeftRect, BeltPackSize);
        Assert.That(leftTurns, Is.EqualTo(new[] { 0, 2, 3 }));

        foreach (var turn in leftTurns)
        {
            var tile = KsRoomRules.DoorTileInRect(KsRoomRules.TurnDoor(door, room.Size, turn), BeltLeftRect);
            Assert.That(tile.X < 0 || tile.Y < 0 || tile.X >= BeltPackSize.X || tile.Y >= BeltPackSize.Y, Is.True,
                $"turn {turn} puts the door at {tile}, inside the pack");
        }
    }

    /// <summary>
    ///     <c>ksTurns</c> keeps only the turns it lists, and a rect that only a forbidden turn fills fits none.
    /// </summary>
    [Test]
    public void TurnsRestrictTheFit()
    {
        var packSize = new Vector2i(20, 20);
        var wide = new Box2i(2, 2, 8, 6);
        var tall = new Box2i(2, 2, 6, 8);

        Assert.That(KsRoomRules.FitsInPack(Room(_turnsRoom), wide, packSize), Is.EqualTo(new[] { 0, 2 }));
        Assert.That(KsRoomRules.FitsInPack(Room(_turnsRoom), tall, packSize), Is.Empty);
        Assert.That(KsRoomRules.FitsInPack(Room(_plainRoom), wide, packSize), Is.EqualTo(new[] { 0, 2 }), "no rule: both turns of its size");
        Assert.That(KsRoomRules.FitsInPack(Room(_plainRoom), tall, packSize), Is.EqualTo(new[] { 1, 3 }), "no rule: both turns of its size");
    }

    /// <summary>
    ///     A room fits a rect the other way round from it only at a quarter turn.
    /// </summary>
    [Test]
    public void TransposedRectNeedsOddTurn()
    {
        var packSize = new Vector2i(17, 17);
        var room = Room(_plainUprightRoom);

        Assert.That(KsRoomRules.FitsInPack(room, new Box2i(0, 0, 7, 5), packSize), Is.EqualTo(new[] { 1, 3 }));
        Assert.That(KsRoomRules.FitsInPack(room, new Box2i(0, 0, 5, 7), packSize), Is.EqualTo(new[] { 0, 2 }));
        Assert.That(KsRoomRules.FitsInPack(room, new Box2i(0, 0, 7, 7), packSize), Is.Empty, "a rect of another size");
    }
}
