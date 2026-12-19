#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Atmos.Components;
using Content.Shared.RCD;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.RCD;

/// <summary>
///     A pipe the RPD or RPLD builds beside a pipe it doesn't overlap stays anchored, and so does the existing one.
/// </summary>
[TestFixture]
public sealed class KsPipePlacementStaysAnchoredTest : InteractionTest
{
    private static readonly EntProtoId RpdPrototype = "RPD";
    private static readonly EntProtoId RpldPrototype = "RPLD";
    private static readonly EntProtoId GasBend = "GasPipeBend";
    private static readonly EntProtoId GasStraight = "GasPipeStraight";
    private static readonly EntProtoId DuctBend = "PlumbingDuctBend";
    private static readonly EntProtoId DuctStraight = "PlumbingDuctStraight";

    private static IEnumerable<object[]> Cases()
    {
        var pipes = new[] { (RpdPrototype, GasBend, 180f), (RpdPrototype, GasStraight, 90f), (RpldPrototype, DuctBend, 180f), (RpldPrototype, DuctStraight, 90f) };
        var layers = new[] { AtmosPipeLayer.Primary, AtmosPipeLayer.Secondary, AtmosPipeLayer.Tertiary };
        var directions = new[] { Direction.South, Direction.East, Direction.North, Direction.West };
        foreach (var (tool, pipe, offset) in pipes)
        foreach (var layer in layers)
        foreach (var direction in directions)
        foreach (var gridDegrees in new[] { 0f, 90f })
            yield return [tool, pipe, offset, layer, direction, gridDegrees];
    }

    [Test]
    [TestCaseSource(nameof(Cases))]
    public async Task NonOverlappingPipeStaysAnchored(EntProtoId tool, EntProtoId pipe, float existingDegrees, AtmosPipeLayer layer, Direction direction, float gridDegrees)
    {
        // Station grids are rarely aligned with the map.
        await Server.WaitPost(() => Transform.SetLocalRotation(MapData.Grid, Angle.FromDegrees(gridDegrees)));
        await RunTicks(3);

        var toolNet = await PlaceInHands(tool);
        var toolUid = ToServer(toolNet);

        var placed = pipe;
        await Server.WaitPost(() =>
        {
            KsRcdTestHelpers.SelectRecipe(SEntMan, toolUid, KsRcdTestHelpers.FindRecipe(SEntMan, ProtoMan, toolUid, pipe));
            KsRcdTestHelpers.SwitchToMode(SEntMan, SPlayer, toolUid, KsRcdTestHelpers.ModeForLayer(layer));
            placed = KsRcdTestHelpers.GetLayerVariant(ProtoMan, pipe, layer);
        });

        await Client.WaitPost(() =>
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new RCDConstructionGhostRotationEvent(toolNet, direction)));
        await RunTicks(5);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        EntityUid existing = default;
        await Server.WaitPost(() =>
        {
            existing = SEntMan.SpawnEntity(placed, tile);
            Transform.SetLocalRotation(existing, direction.ToAngle() + Angle.FromDegrees(existingDegrees));
        });
        await RunTicks(3);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, tile);
        await RunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(existing).Anchored, Is.True,
                $"The existing {placed} must stay anchored.");
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == placed.Id)
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1), $"{tool} should build a {placed} beside the one it doesn't overlap.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(added[0]).Anchored, Is.True,
                $"The {placed} {tool} built must stay anchored.");
        });
    }
}
