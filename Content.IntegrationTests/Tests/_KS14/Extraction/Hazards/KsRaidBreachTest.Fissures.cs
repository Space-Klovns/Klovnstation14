#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Fissures instead of straight bands, on the same facility: the same rules, wall bites that only ever open onto
///         the void, and torn floor only round the holes.
/// </summary>
public sealed partial class KsRaidBreachTest
{
    private readonly ProtoId<KsRaidThemePrototype> _themeFissure = "KsTestRaidThemeBreachFissure";
    private readonly ProtoId<KsRaidThemePrototype> _themeFissureBites = "KsTestRaidThemeBreachFissureBites";
    private readonly ProtoId<KsRaidThemePrototype> _themeFissureEdges = "KsTestRaidThemeBreachFissureEdges";
    private static readonly ProtoId<ContentTileDefinition> LatticeTile = "Lattice";
    private static readonly ProtoId<ContentTileDefinition> DarkTile = "FloorDark";

    private const int FissureSeeds = 12;

    [TestPrototypes]
    private const string FissurePrototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeBreachFissure
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      shape: Fissure
      fissureMinWidth: 1
      fissureMaxWidth: 3
      meander: 0.5
      largeChance: 0.3
      largeMaxWidth: 4
      shapesPerAxis: 12
      islandLoot: KsTestBreachLootTable
      edgeMarker: KsTestBreachEdge
      minDetour: 12

- type: ksRaidTheme
  id: KsTestRaidThemeBreachFissureBites
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      shape: Fissure
      meander: 0.5
      shapesPerAxis: 12
      wallBites: true
      edgeMarker: KsTestBreachEdge
      minDetour: 12

- type: ksRaidTheme
  id: KsTestRaidThemeBreachFissureEdges
  dungeon: KsTestRaidConfigNarrow
  zones:
  - breaches:
      minPerGroup: 3
      maxPerGroup: 3
      shape: Fissure
      meander: 0.5
      shapesPerAxis: 12
      edgeMarker: KsTestBreachEdge
      minDetour: 12
      edgeChance: 1
      edgeTiles:
      - tile: Lattice
        weight: 1
      - tile: FloorDark
        weight: 1
";

    /// <summary>
    ///     Whether the tiles are no straight band: neither every column nor every row of them covers the same run.
    /// </summary>
    private static bool IsCrooked(IReadOnlyCollection<Vector2i> tiles)
    {
        static bool Uneven(IEnumerable<IGrouping<int, int>> lines)
        {
            return lines.Select(line => string.Join(",", line.OrderBy(value => value))).Distinct().Count() > 1;
        }

        return Uneven(tiles.GroupBy(tile => tile.X, tile => tile.Y)) && Uneven(tiles.GroupBy(tile => tile.Y, tile => tile.X));
    }

    /// <summary>
    ///     Takes the floor and walls out east of the dead end and north of it, so its outer walls there have only the
    ///         void beyond them.
    /// </summary>
    private async Task Hollow(Facility facility)
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 40; x <= Right; x++)
            {
                for (var y = 0; y <= Top; y++)
                {
                    if (x < 53 && y < 14)
                        continue;

                    var tile = new Vector2i(x, y);
                    foreach (var anchoredUid in mapSystem.GetAnchoredEntities(facility.Grid.Owner, facility.Grid.Comp, tile).ToList())
                    {
                        SEntMan.DeleteEntity(anchoredUid);
                    }

                    mapSystem.SetTile(facility.Grid, tile, Tile.Empty);
                }
            }
        });

        await Pair.RunTicksSync(2);
    }

    [Test]
    public async Task FissuresKeepEveryRuleOfABand()
    {
        var sawCut = false;
        var sawIsland = false;
        var sawCrooked = false;
        for (var seed = 0; seed < FissureSeeds; seed++)
        {
            var facility = await Build();
            await Carve(facility, _themeFissure, seed);

            await Server.WaitAssertion(() =>
            {
                var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                sawCut |= hazard.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Cut);
                sawIsland |= hazard.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Island);
                sawCrooked |= hazard.Breaches.Any(breach => IsCrooked(breach.Carved));

                var carved = GetCarved(hazard);
                Assert.Multiple(() =>
                {
                    Assert.That(hazard.Breaches, Is.Not.Empty, $"seed {seed}: no fissure was carved");
                    AssertLayoutKept(facility, seed);

                    // Clear of every door and the floor either side of it, corners included.
                    var doorway = Doors.SelectMany(door => Neighbours.Select(offset => door + offset).Where(facility.Walkable.Contains).Append(door)).ToList();
                    var nearDoor = carved.Where(tile => doorway.Any(door => Math.Abs(tile.X - door.X) <= 1 && Math.Abs(tile.Y - door.Y) <= 1)).ToList();
                    Assert.That(nearDoor, Is.Empty, $"seed {seed}: carved beside a door");

                    // Without bites, a fissure stays in its room.
                    Assert.That(carved.Where(tile => !facility.Walkable.Contains(tile)), Is.Empty, $"seed {seed}: carved outside a room");
                });
            });

            await Remove(facility);
        }

        Assert.Multiple(() =>
        {
            Assert.That(sawCut && sawIsland, Is.True, "over the seeds, both kinds were carved");
            Assert.That(sawCrooked, Is.True, "over the seeds, a fissure was no straight band");
        });
    }

    [Test]
    public async Task WallBitesOnlyEverOpenOntoTheVoid()
    {
        var sawBite = false;
        for (var seed = 0; seed < FissureSeeds; seed++)
        {
            foreach (var hollow in new[] { false, true })
            {
                var facility = await Build();
                if (hollow)
                    await Hollow(facility);

                await Carve(facility, _themeFissureBites, seed);

                await Server.WaitAssertion(() =>
                {
                    var hazard = SComp<KsRaidHazardComponent>(facility.RaidMap.Owner);
                    AssertLayoutKept(facility, seed);
                    foreach (var breach in hazard.Breaches)
                    {
                        var bites = breach.Carved.Where(tile => !facility.Walkable.Contains(tile)).ToList();
                        sawBite |= bites.Count > 0;
                        if (!hollow)
                            Assert.That(bites, Is.Empty, $"seed {seed}: a bite with a wall beyond it");

                        foreach (var bite in bites)
                        {
                            var roomSide = Neighbours.Count(offset => breach.Carved.Contains(bite + offset) && facility.Walkable.Contains(bite + offset));
                            var walkable = Neighbours.Where(offset => facility.Walkable.Contains(bite + offset) && !breach.Carved.Contains(bite + offset)).ToList();
                            var voidBeside = Neighbours.Count(offset => !HasFloor(facility, bite + offset) && !breach.Carved.Contains(bite + offset));
                            Assert.Multiple(() =>
                            {
                                Assert.That(roomSide, Is.EqualTo(1), $"seed {seed}: the bite at {bite} leads on from the fissure's end");
                                Assert.That(walkable, Is.Empty, $"seed {seed}: the bite at {bite} opens onto a walk");
                                Assert.That(voidBeside, Is.GreaterThan(0), $"seed {seed}: the bite at {bite} has no void beyond it");
                            });
                        }
                    }
                });

                await Remove(facility);
            }
        }

        Assert.That(sawBite, Is.True, "over the seeds, a wall with only void beyond it was bitten");
    }

    [Test]
    public async Task TornFloorLiesOnlyRoundTheHoles()
    {
        var sawLattice = false;
        var sawDark = false;
        for (var seed = 0; seed < FissureSeeds; seed++)
        {
            foreach (var themeId in new[] { _themeFissureEdges, _themeFissure })
            {
                var facility = await Build();
                await Carve(facility, themeId, seed);

                await Server.WaitAssertion(() =>
                {
                    var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
                    var mapSystem = SEntMan.System<SharedMapSystem>();
                    var carved = GetCarved(SComp<KsRaidHazardComponent>(facility.RaidMap.Owner));
                    var torn = new HashSet<Vector2i>();
                    var tileEnumerator = mapSystem.GetAllTiles(facility.Grid.Owner, facility.Grid.Comp);
                    while (tileEnumerator.MoveNext(out var tileRef))
                    {
                        var id = tileDefinitionManager[tileRef.Value.Tile.TypeId].ID;
                        sawLattice |= id == LatticeTile.Id;
                        sawDark |= id == DarkTile.Id;
                        if (id == LatticeTile.Id || id == DarkTile.Id)
                            torn.Add(tileRef.Value.GridIndices);
                    }

                    // Every chance is one: every kept floor tile beside a hole is torn, and nothing else.
                    var expected = themeId == _themeFissureEdges
                        ? facility.Walkable.Where(tile => HasFloor(facility, tile) && Neighbours.Any(offset => carved.Contains(tile + offset))).ToHashSet()
                        : new HashSet<Vector2i>();

                    Assert.That(torn, Is.EquivalentTo(expected), $"seed {seed}, {themeId}: torn floor");
                });

                await Remove(facility);
            }
        }

        Assert.That(sawLattice && sawDark, Is.True, "both edge tiles were drawn");
    }
}
