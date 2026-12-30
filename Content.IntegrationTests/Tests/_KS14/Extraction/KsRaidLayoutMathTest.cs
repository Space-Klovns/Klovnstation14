#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Security;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The parts of a raid's layout that are plain functions of their arguments, checked without a server.
/// </summary>
[TestFixture]
public sealed class KsRaidLayoutMathTest
{
    private readonly ProtoId<DungeonRoomPrototype> _controlRoom = "KsRaidTurretControlRoom";

    /// <summary>
    ///     What makes a placed special room unusable: missing, its door joined to nothing, or not among the rooms
    ///         walked to. Each is an attempt's failure.
    /// </summary>
    [Test]
    public void TestSpecialRoomProblems()
    {
        const int roomIndex = 5;
        var records = new KsRaidDungeonRoomRecords();
        var raidRoomOf = new Dictionary<int, int> { [roomIndex] = 0 };

        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, null, raidRoomOf), Does.Contain("was not placed"), "no records");
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Does.Contain("was not placed"), "not among them");

        records.SpecialRooms.Add(new KsDungeonSpecialRoom(roomIndex, _controlRoom));
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Is.Null, "placed and walked to");
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, new Dictionary<int, int>()), Does.Contain("cannot be walked to"), "not reached");

        records.Unreachable.Add(roomIndex);
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf), Does.Contain("joined to no corridor"), "door joined to nothing");

        // A room asked for twice, placed once: the second is the one not placed.
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, records, raidRoomOf, occurrence: 1), Does.Contain("was not placed"), "second request");

        var missing = new KsRaidDungeonRoomRecords();
        missing.Missing.Add(_controlRoom);
        Assert.That(KsRaidLayoutSystem.GetSpecialRoomProblem(_controlRoom, missing, raidRoomOf), Does.Contain("was not placed"), "recorded missing");
    }

    /// <summary>
    ///     A room's bounds hold its last column and row, so a tile two steps right of (or above) a room is two from
    ///         it, nearer than a room three away. The far room's group comes first, so a tie would pick it.
    /// </summary>
    [Test]
    public void TilesBesideARoomCountItsLastColumnAndRow()
    {
        var raidMap = new KsRaidMapComponent();
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(0, 0, 2, 2) });
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(7, 0, 9, 2) });
        raidMap.Rooms.Add(new KsRaidRoom { Bounds = new Box2i(0, 7, 2, 9) });
        var groups = new List<(int Zone, List<int> Rooms)> { (0, [1, 2]), (0, [0]) };

        Assert.That(KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, new Vector2i(4, 1), zone: 0), Is.EqualTo(1),
            "a tile two right of a room should go to that room's group, not to one three away");
        Assert.That(KsRaidTileSystem.GetGroupIndexOfTile(raidMap, groups, new Vector2i(1, 4), zone: 0), Is.EqualTo(1),
            "a tile two above a room should go to that room's group, not to one three away");
    }
}
