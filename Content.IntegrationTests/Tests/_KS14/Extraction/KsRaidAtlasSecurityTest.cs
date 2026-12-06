#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.FieldGenerator;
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

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the security fixtures hand-placed in the SS-X04 atlas's rooms (<c>Tools/_KS14/Extraction/ssx04.ascii</c>):
///         none on a tile where the room's entrance goes; every generator faces a partner within range with only free
///         floor between; and, with every fixture tile and field line taken as a wall, the room's four entrances still
///         lead to one another. The module's data is not static, so the YAML linter does not demand it of public
///         checkouts; without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidAtlasSecurityTest : GameTest
{
    private readonly EntProtoId _gate = "KsRaidTeslaGate";
    private readonly EntProtoId _generator = "KsRaidPersonnelShieldGen";
    private readonly EntProtoId _atlasRoom = "KsSsx04Core7x7b";

    private static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private sealed record Placed(EntProtoId Prototype, Vector2i Tile, Angle Rotation);

    private static Vector2i GetFacing(Placed generator)
    {
        var direction = generator.Rotation.RoundToCardinalAngle().ToWorldVec();
        return new Vector2i((int) MathF.Round(direction.X), (int) MathF.Round(direction.Y));
    }

    [Test]
    public async Task AtlasFixturesLeaveTheEntrancesOpenAndEveryGeneratorHasAPartner()
    {
        if (!SProtoMan.HasIndex<DungeonRoomPrototype>(_atlasRoom.Id))
        {
            Assert.Ignore("The SS-X04 atlas is module data and the module is not here.");
            return;
        }

        var atlasPath = SProtoMan.Index<DungeonRoomPrototype>(_atlasRoom.Id).AtlasPath;
        var rooms = SProtoMan.EnumeratePrototypes<DungeonRoomPrototype>().Where(room => room.AtlasPath == atlasPath).ToList();
        Assert.That(SProtoMan.Index(_generator).TryComp<KsFieldGeneratorComponent>(out var generatorComponent, SEntMan.ComponentFactory), Is.True);
        var range = generatorComponent!.Range;

        var placed = new List<Placed>();
        var blockedTiles = new HashSet<Vector2i>();
        await Server.WaitPost(() =>
        {
            var options = DeserializationOptions.Default with { InitializeMaps = false };
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadMap(atlasPath, out var map, out var grids, options), "the atlas should load");
            var grid = grids!.First();
            var mapSystem = SEntMan.System<SharedMapSystem>();

            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
            {
                if (transformComponent.GridUid != grid.Owner || metaDataComponent.EntityPrototype is not { } prototype)
                    continue;

                var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
                if (prototype.ID == _gate.Id || prototype.ID == _generator.Id)
                {
                    placed.Add(new Placed(prototype.ID, tile, transformComponent.LocalRotation));
                    continue;
                }

                if (SEntMan.TryGetComponent<PhysicsComponent>(uid, out var physicsComponent)
                    && physicsComponent.CanCollide
                    && physicsComponent.Hard
                    && (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0)
                {
                    blockedTiles.Add(tile);
                }
            }
        });

        var generators = placed.Where(fixture => fixture.Prototype == _generator).ToList();
        var fixtureTiles = placed.Select(fixture => fixture.Tile).ToHashSet();
        var roomsWithFixtures = 0;

        foreach (var room in rooms)
        {
            var bounds = new Box2i(room.Offset, room.Offset + room.Size);
            bool Inside(Vector2i tile) => bounds.Contains(tile) && tile.X < bounds.Right && tile.Y < bounds.Top;

            var roomFixtures = placed.Where(fixture => Inside(fixture.Tile)).ToList();
            if (roomFixtures.Count == 0)
                continue;

            roomsWithFixtures++;
            var entrances = new[]
            {
                room.Offset + new Vector2i(room.Size.X / 2, 0),
                room.Offset + new Vector2i(room.Size.X / 2, room.Size.Y - 1),
                room.Offset + new Vector2i(0, room.Size.Y / 2),
                room.Offset + new Vector2i(room.Size.X - 1, room.Size.Y / 2),
            };

            var walls = new HashSet<Vector2i>(blockedTiles);
            foreach (var fixture in roomFixtures)
            {
                Assert.That(entrances, Does.Not.Contain(fixture.Tile), $"{room.ID}: a {fixture.Prototype} stands on a tile where the room is entered");
                walls.Add(fixture.Tile);
            }

            foreach (var generator in roomFixtures.Where(fixture => fixture.Prototype == _generator))
            {
                var direction = GetFacing(generator);
                var line = new List<Vector2i>();
                var tile = generator.Tile + direction;
                Placed? partner = null;
                for (var distance = 1; distance <= range && partner == null; distance++, tile += direction)
                {
                    partner = generators.FirstOrDefault(other => other.Tile == tile);
                    if (partner == null)
                        line.Add(tile);
                }

                Assert.That(partner, Is.Not.Null, $"{room.ID}: the generator at {generator.Tile} has no generator in range along its facing");
                Assert.That(GetFacing(partner!), Is.EqualTo(-GetFacing(generator)), $"{room.ID}: the generator at {partner.Tile} does not face the one at {generator.Tile}");
                Assert.That(line.Where(blockedTiles.Contains).Concat(line.Where(fixtureTiles.Contains)), Is.Empty, $"{room.ID}: something other than free floor lies between the generators at {generator.Tile} and {partner.Tile}");
                walls.UnionWith(line);
            }

            var reached = new HashSet<Vector2i> { entrances[0] };
            var queue = new Queue<Vector2i>(reached);
            while (queue.TryDequeue(out var tile))
            {
                foreach (var offset in Neighbours)
                {
                    var next = tile + offset;
                    if (Inside(next) && !walls.Contains(next) && reached.Add(next))
                        queue.Enqueue(next);
                }
            }

            Assert.That(entrances.Where(entrance => !reached.Contains(entrance)), Is.Empty, $"{room.ID}: the fixtures cut off some of the room's entrances from each other");
        }

        Assert.That(roomsWithFixtures, Is.GreaterThanOrEqualTo(2), "precondition: the atlas has fewer rooms with fixtures than were placed, so little was checked");
    }
}
