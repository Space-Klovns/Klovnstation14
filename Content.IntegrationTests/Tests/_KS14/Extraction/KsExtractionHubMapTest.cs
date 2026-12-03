#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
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
}
