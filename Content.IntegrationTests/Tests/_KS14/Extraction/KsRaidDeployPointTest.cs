#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Where the deploy pad puts someone: among the raid's insertions and extra points, one no living mob can see.
///         Mechanism test, on this fixture's rule and theme over the test dungeon, with the test mob as the watcher.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidDeployPointSystem))]
public sealed class KsRaidDeployPointTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleDeployPoints";
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;

    /// <summary>
    ///     Game time generation may take, every attempt included; generous rather than tuned.
    /// </summary>
    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Picks asked for at once: three or more points picked at random would all be the unseen one about once in
    ///         three and a half billion.
    /// </summary>
    private const int Picks = 20;

    /// <summary>
    ///     Extra deploy points the test gives the raid.
    /// </summary>
    private const int ExtraPoints = 4;

    // The test theme with sight shorter than one tile, so only the point a watcher stands on is inside its sight, without
    //     relying on the dungeon's geometry.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeDeployPoints
  dungeon: KsTestRaidConfig
  insertionCount: 2
  deploySightRange: 0.5
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  zones:
  - maxDistanceFraction: 0.2
  - maxDistanceFraction: 0.6
  - {}

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleDeployPoints
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeDeployPoints
";

    /// <summary>
    ///     With a mob on every point but one out of its sight, every pick is that one; with a mob on that one too, a
    ///         point is still picked.
    /// </summary>
    [Test]
    public async Task DeployPrefersPointsNobodySees()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        var hidden = default(Vector2i);
        var points = new List<Vector2i>();
        await Server.WaitPost(() =>
        {
            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(raidMapUid);
            var sightRange = SProtoMan.Index(raidMap.Theme).DeploySightRange;
            var gridUid = raidMap.GridUid;
            var gridComp = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var turf = SEntMan.System<TurfSystem>();
            // Set here, as how many the generation finds room for depends on the dungeon it made.
            raidMap.ExtraInsertionTiles.Clear();
            raidMap.ExtraInsertionTiles.AddRange(raidMap.Distance.Keys
                .Where(tile => !raidMap.InsertionTiles.Contains(tile) && !turf.IsTileBlocked(gridUid, tile, CollisionGroup.MobMask, grid: gridComp))
                .OrderByDescending(tile => raidMap.Distance[tile])
                .Take(ExtraPoints));
            Assert.That(raidMap.ExtraInsertionTiles, Has.Count.EqualTo(ExtraPoints), "precondition: the raid has open floor for the extra points");
            points = raidMap.InsertionTiles.Concat(raidMap.ExtraInsertionTiles).ToList();

            // The point farthest from every other: any distinct tile is out of the shorter-than-a-tile sight range.
            hidden = points.MaxBy(point => points.Where(other => other != point).Min(other => (other - point).Length));
            Assert.That(points.Where(other => other != hidden).Min(other => (other - hidden).Length), Is.GreaterThan(sightRange),
                "precondition: one point is out of sight range of every other");

            foreach (var point in points.Where(point => point != hidden))
            {
                SEntMan.SpawnAtPosition(_mob, TileCoordinates(raidMap, point));
            }
        });

        await Server.WaitAssertion(() =>
        {
            for (var pick = 0; pick < Picks; pick++)
            {
                Assert.That(PickTile(raidMapUid), Is.EqualTo(hidden), "the deploy should land on the one point nobody sees");
            }

            SEntMan.SpawnAtPosition(_mob, TileCoordinates(SEntMan.GetComponent<KsRaidMapComponent>(raidMapUid), hidden));
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(points, Does.Contain(PickTile(raidMapUid)), "with every point seen, the deploy should still land on one");
        });
    }

    private Vector2i? PickTile(EntityUid raidMapUid)
    {
        if (!Server.System<KsRaidDeployPointSystem>().TryPickDeployTile(raidMapUid, out var coordinates))
            return null;

        var gridUid = coordinates.EntityId;
        return Server.System<SharedMapSystem>().TileIndicesFor(gridUid, SEntMan.GetComponent<MapGridComponent>(gridUid), coordinates);
    }

    private EntityCoordinates TileCoordinates(KsRaidMapComponent raidMap, Vector2i tile)
    {
        var grid = SEntMan.GetComponent<MapGridComponent>(raidMap.GridUid);
        return Server.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, grid, tile);
    }
}
