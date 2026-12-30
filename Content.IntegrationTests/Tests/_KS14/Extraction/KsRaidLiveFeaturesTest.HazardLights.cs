#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Security;
using Content.Shared.Light.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The live raids are dotted with lit yellow hazard lights at their hazards: every light is shining at the start (the
///         plant is on), a raid has at least <see cref="MinLights"/> of them, and every kind of gate, connector fixture
///         and tripwire a raid has is marked by at least one over the seeds.
/// </summary>
public sealed partial class KsRaidLiveFeaturesTest
{
    private readonly EntProtoId _stockLight = "PoweredLightHazardYellow";

    private const int LightSettleTicks = 10;

    /// <summary>
    ///     The fewest lit hazard lights any raid of the module has: the plant's, the turret signs', and some at the gates.
    /// </summary>
    private const int MinLights = 6;

    /// <summary>
    ///     How far, in tiles on either axis, a light of a fixture may stand from any of its tiles.
    /// </summary>
    private const int MarkReach = 5;

    /// <summary>
    ///     Every hazard light shines, and there are enough of them; counts the fixtures of each kind with one by them.
    /// </summary>
    private void CheckHazardLights(EntityUid mapUid, string label, Dictionary<string, (int Fixtures, int Marked)> marked)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var gridUid = raidMap.GridUid == default ? mapUid : raidMap.GridUid;
        var grid = SComp<MapGridComponent>(gridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();

        var lights = new List<Vector2i>();
        var query = SEntMan.AllEntityQueryEnumerator<PoweredLightComponent, MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var poweredLightComponent, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || metaDataComponent.EntityPrototype?.ID != _stockLight.Id)
                continue;

            Assert.That(poweredLightComponent.CurrentLit, Is.True, $"{label}: a hazard light is dark at the raid's start");
            lights.Add(mapSystem.TileIndicesFor(gridUid, grid, transformComponent.Coordinates));
        }

        Assert.That(lights, Has.Count.AtLeast(MinLights), $"{label}: lit hazard lights");
        TestContext.Out.WriteLine($"{label}: {lights.Count} lit hazard lights");

        var sites = new List<(string Kind, List<Vector2i> Tiles)>();
        if (SEntMan.TryGetComponent<KsRaidSecurityComponent>(mapUid, out var security))
            sites.AddRange(security.Fixtures.Select(fixture => (fixture.Kind.ToString(), fixture.Tiles)));

        foreach (var (kind, tiles) in sites)
        {
            var isMarked = lights.Exists(light => tiles.Exists(tile => Math.Max(Math.Abs(light.X - tile.X), Math.Abs(light.Y - tile.Y)) <= MarkReach));
            var (fixtures, markedCount) = marked.GetValueOrDefault(kind);
            marked[kind] = (fixtures + 1, markedCount + (isMarked ? 1 : 0));
        }
    }
    private static void CheckMarkedFixtures(Dictionary<string, (int Fixtures, int Marked)> marked, int raids)
    {
        Assert.That(marked, Is.Not.Empty, "no raid had a security fixture to mark");
        foreach (var (kind, (fixtures, markedCount)) in marked)
        {
            TestContext.Out.WriteLine($"{kind}: {markedCount} of {fixtures} marked by a light over {raids} raids");
            // A connector's gate stands in its room, which takes no hazard light: its jamb spots are reserved.
            if (kind == nameof(KsRaidSecurityKind.ConnectorGate))
                continue;

            Assert.That(markedCount, Is.GreaterThan(0), $"no {kind} out of {fixtures} has a hazard light by it");
        }
    }
}
