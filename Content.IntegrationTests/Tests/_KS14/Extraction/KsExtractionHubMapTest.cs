#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared.Tag;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The hub is a ship under way, and its moving parallax assumes the grid sits where it was mapped, facing north: a
///         station grid is otherwise given a random offset and rotation on load. A content test: it needs the private
///         module's data, and is skipped without it.
/// </summary>
[TestFixture]
public sealed class KsExtractionHubMapTest : GameTest
{
    private readonly ProtoId<GameMapPrototype> _hubMap = "KsExtractionHub";

    [Test]
    public async Task HubGridLoadsWhereItWasMappedAndUnrotated()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        await Server.WaitAssertion(() =>
        {
            var mapLoader = Server.System<MapLoaderSystem>();
            var ticker = Server.System<GameTicker>();
            var proto = SProtoMan.Index(_hubMap);

            // The reference: the file loaded as it is, with nothing placing the grid.
            Assert.That(mapLoader.TryLoadMap(proto.MapPath, out var referenceMap, out var referenceGrids, DeserializationOptions.Default with { InitializeMaps = true }),
                "the hub file should load");
            var mapped = referenceGrids!.Select(grid => (SEntMan.GetComponent<TransformComponent>(grid).LocalPosition,
                SEntMan.GetComponent<TransformComponent>(grid).LocalRotation)).ToList();
            Assert.That(mapped, Is.Not.Empty, "the hub file has a grid");

            var loaded = ticker.LoadGameMap(proto, out var mapId, DeserializationOptions.Default with { InitializeMaps = true });
            var placed = loaded
                .Where(uid => SEntMan.HasComponent<MapGridComponent>(uid))
                .Select(uid => (SEntMan.GetComponent<TransformComponent>(uid).LocalPosition, SEntMan.GetComponent<TransformComponent>(uid).LocalRotation))
                .ToList();

            Assert.That(placed, Has.Count.EqualTo(mapped.Count), "the hub should load as many grids as it was mapped with");
            foreach (var (position, rotation) in placed)
            {
                Assert.That(rotation.Theta, Is.EqualTo(0).Within(0.0001), "the hub grid should face north");
                Assert.That(mapped.Any(reference => (reference.LocalPosition - position).Length() < 0.001f),
                    Is.True, $"the hub grid should sit where it was mapped, not at {position}");
            }

            SEntMan.DeleteEntity(Server.System<SharedMapSystem>().GetMapOrInvalid(mapId));
            SEntMan.DeleteEntity(referenceMap!.Value.Owner);
        });
    }

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";
    private static readonly EntProtoId MissionBoardProto = "KsRaidMissionBoard";

    /// <summary>
    ///     The fence's bounty board is on the hub: one board, hung on a wall tile the players can see from the hub's
    ///         floor, so its window can be opened and its notes read.
    /// </summary>
    [Test]
    public async Task HubHasOneMissionBoardOnAWall()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        await Server.WaitAssertion(() =>
        {
            var ticker = Server.System<GameTicker>();
            var mapSystem = Server.System<SharedMapSystem>();
            var tagSystem = Server.System<TagSystem>();
            ticker.LoadGameMap(SProtoMan.Index(_hubMap), out var mapId, DeserializationOptions.Default with { InitializeMaps = true });

            var boards = new List<EntityUid>();
            var query = SEntMan.EntityQueryEnumerator<KsRaidMissionBoardComponent, TransformComponent, MetaDataComponent>();
            while (query.MoveNext(out var boardUid, out _, out var transform, out var metaData))
            {
                // The sell hatch mirrors the missions too; the board is the entity made from the board's prototype.
                if (transform.MapID == mapId && metaData.EntityPrototype != null && metaData.EntityPrototype.ID == MissionBoardProto.Id)
                    boards.Add(boardUid);
            }

            Assert.That(boards, Has.Count.EqualTo(1), "the hub should carry exactly one mission board");

            var boardTransform = SEntMan.GetComponent<TransformComponent>(boards[0]);
            Assert.That(SEntMan.TryGetComponent(boardTransform.ParentUid, out MapGridComponent? grid), "the board hangs on the hub's grid");
            var tile = mapSystem.CoordinatesToTile(boardTransform.ParentUid, grid!, boardTransform.Coordinates);
            var onWall = mapSystem.GetAnchoredEntities(boardTransform.ParentUid, grid!, tile).Any(uid => tagSystem.HasTag(uid, WallTag));
            Assert.That(onWall, "the board should hang on a wall tile");

            SEntMan.DeleteEntity(mapSystem.GetMapOrInvalid(mapId));
        });
    }
}
