#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural.DungeonJob;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     Content: every room a sectored dungeon config can put in a gate slot has its doors where the preset validation
///         assumes (<see cref="KsDungeonSectors.GateSlotDoors"/>), in every way it can be turned into either shape of
///         slot. The validation checks a slot's margins from those assumed doors only, so a gate room with doors
///         elsewhere would land them nearer another area than it allows.
/// </summary>
[TestFixture]
[TestOf(typeof(KsDungeonSectors))]
public sealed class KsGateRoomGeometryTest : GameTest
{
    [Test]
    public async Task GateRoomDoorsMatchTheSlot()
    {
        await Server.WaitAssertion(() =>
        {
            var checkedPlacements = 0;
            var problems = new List<string>();
            foreach (var config in SProtoMan.EnumeratePrototypes<DungeonConfigPrototype>())
            {
                foreach (var layer in config.Layers)
                {
                    if (layer is not KsSectorDunGen sectorLayer)
                        continue;

                    foreach (var connector in SProtoMan.EnumeratePrototypes<KsDungeonConnectorRoomPrototype>())
                    {
                        // The gate pool, as the layer draws it: straight rooms its whitelist names.
                        var room = SProtoMan.Index(connector.Room);
                        if (connector.Outer.Side.GetOpposite() != connector.Inner.Side || !DungeonJob.KsWhitelisted(sectorLayer.GateRooms, room))
                            continue;

                        foreach (var slot in new[] { new Box2i(0, 0, 5, 3), new Box2i(0, 0, 3, 5) })
                        {
                            var (doorA, _, doorB, _) = KsDungeonSectors.GateSlotDoors(slot)!.Value;
                            for (var quarter = 0; quarter < 4; quarter++)
                            {
                                // Turned into the slot as the dungeon job turns it; only turns that fill the slot are used.
                                var turnedSize = quarter % 2 == 0 ? room.Size : new Vector2i(room.Size.Y, room.Size.X);
                                if (turnedSize != slot.Size)
                                    continue;

                                var transform = Matrix3Helpers.CreateTransform(slot.Center, new Angle(quarter * System.Math.PI / 2));
                                var outer = DungeonJob.KsConnectorTile(room, connector.Outer, transform, beyondEdge: true);
                                var inner = DungeonJob.KsConnectorTile(room, connector.Inner, transform, beyondEdge: true);
                                checkedPlacements++;

                                var matches = (outer == doorA && inner == doorB) || (outer == doorB && inner == doorA);
                                if (!matches)
                                    problems.Add($"{config.ID}: gate room {connector.ID} turned {quarter * 90} in a {slot.Size} slot has doors {outer} and {inner}, the slot assumes {doorA} and {doorB}");
                            }
                        }
                    }
                }
            }

            Assert.That(checkedPlacements, Is.Positive, "no gate room was checked");
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        });
    }
}
