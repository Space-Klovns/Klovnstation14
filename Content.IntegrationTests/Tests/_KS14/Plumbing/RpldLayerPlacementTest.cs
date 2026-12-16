#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     The RPLD places layered plumbing on the selected layer and connects it only to plumbing on that layer.
/// </summary>
[TestFixture]
public sealed class RpldLayerPlacementTest : InteractionTest
{
    private static readonly EntProtoId RpldPrototype = "RPLD";
    private const string PlumbingDuctsCategory = "PlumbingDucts";

    private ProtoId<RCDPrototype> FindLayeredFourwayDuctRecipe(RCDComponent rpld, out EntProtoId baseId)
    {
        foreach (var id in rpld.AvailablePrototypes)
        {
            var recipe = ProtoMan.Index(id);
            if (!recipe.HasLayers || recipe.Prototype == null || recipe.Category != PlumbingDuctsCategory)
                continue;

            if (!ProtoMan.TryIndex<EntityPrototype>(recipe.Prototype, out var prototype)
                || !prototype.TryComp<NodeContainerComponent>(out var nodes, Factory)
                || !nodes!.Nodes.Values.OfType<PlumbingNode>().Any(node => node.OriginalPipeDirection == PipeDirection.Fourway))
                continue;

            baseId = new EntProtoId(recipe.Prototype);
            return id;
        }

        Assert.Fail("The RPLD offers no layered fourway duct recipe.");
        baseId = default;
        return default;
    }

    private async Task SetRpldRecipeAndMode(EntityUid rpldUid, ProtoId<RCDPrototype> settingId, RpdMode targetMode)
    {
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<RCDComponent>(rpldUid);
            SEntMan.EventBus.RaiseLocalEvent(rpldUid, new RCDSystemMessage(settingId));

            for (var step = 0; step < 4 && component.CurrentMode != targetMode; step++)
            {
                var verbEvent = new GetVerbsEvent<UtilityVerb>(
                    SPlayer, rpldUid, null, null,
                    canInteract: true, canComplexInteract: true, canAccess: true,
                    new List<VerbCategory>());
                SEntMan.EventBus.RaiseLocalEvent(rpldUid, verbEvent, true);
                Assert.That(verbEvent.Verbs, Is.Not.Empty, "The RPLD has no switch-mode verb.");
                verbEvent.Verbs.First().Act!.Invoke();
            }

            Assert.That(component.CurrentMode, Is.EqualTo(targetMode), "Could not switch the RPLD to the target mode.");
        });
    }

    [Test]
    public async Task RpldPlacesLayeredDuctOnSelectedLayerAndOnlyConnectsToIt()
    {
        var rpld = await PlaceInHands(RpldPrototype);
        var rpldUid = ToServer(rpld);

        ProtoId<RCDPrototype> settingId = default;
        EntProtoId baseDuct = default;
        EntProtoId expectedVariant = default;
        EntProtoId primaryVariant = default;
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<RCDComponent>(rpldUid);
            Assert.That(component.IsRPLD, Is.True, "The RPLD must be flagged as an RPLD.");
            settingId = FindLayeredFourwayDuctRecipe(component, out baseDuct);
            var prototype = ProtoMan.Index(baseDuct);
            Assert.That(prototype.TryComp<AtmosPipeLayersComponent>(out var pipeLayers, Factory), Is.True,
                $"{baseDuct} has no AtmosPipeLayers.");
            Assert.That(ProtoMan.TryGetVariantCollection<EntityPrototype>(prototype, out var variants), Is.True,
                $"{baseDuct} has no layer variants.");
            Assert.That(variants, Has.Count.EqualTo((int)pipeLayers!.NumberOfPipeLayers),
                $"{baseDuct} variant count does not match its pipe layers.");
            expectedVariant = new EntProtoId(variants![(int)AtmosPipeLayer.Secondary].Id);
            primaryVariant = new EntProtoId(variants[(int)AtmosPipeLayer.Primary].Id);
            Assert.That(expectedVariant, Is.Not.EqualTo(baseDuct), "The secondary variant must be a different prototype.");
        });

        var targetOffset = new Vector2(1, 1);
        var neighborOffsets = new[]
        {
            new Vector2(0, 1),
            new Vector2(1, 0),
            new Vector2(2, 1),
            new Vector2(1, 2),
        };
        EntityCoordinates TileAt(Vector2 offset) =>
            Transform.WithEntityId(new EntityCoordinates(SPlayer, offset), MapData.Grid);

        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(TileAt(targetOffset)), MapData.Grid);
        foreach (var offset in neighborOffsets)
            await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(TileAt(offset)), MapData.Grid);

        await SetRpldRecipeAndMode(rpldUid, settingId, RpdMode.Secondary);

        var neighbors = new List<(EntityUid Secondary, EntityUid Primary)>();
        await Server.WaitPost(() =>
        {
            foreach (var offset in neighborOffsets)
            {
                var coords = TileAt(offset);
                var secondary = SEntMan.SpawnAtPosition(expectedVariant, coords);
                var primary = SEntMan.SpawnAtPosition(primaryVariant, coords);
                neighbors.Add((secondary, primary));
            }
        });
        await Server.WaitRunTicks(5);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, TileAt(targetOffset));
        await Server.WaitRunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var matches = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                              && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var metadata)
                              && metadata.EntityPrototype?.ID == expectedVariant.Id)
                .ToList();
            Assert.That(matches, Has.Count.EqualTo(1), $"The RPLD should have spawned {expectedVariant}.");

            var spawned = matches[0];
            var layersComponent = SEntMan.GetComponent<AtmosPipeLayersComponent>(spawned);
            Assert.That(layersComponent.CurrentPipeLayer, Is.EqualTo(AtmosPipeLayer.Secondary),
                $"{expectedVariant} was spawned on {layersComponent.CurrentPipeLayer}, not Secondary.");

            var spawnedNodes = SEntMan.GetComponent<NodeContainerComponent>(spawned).Nodes.Values.OfType<PlumbingNode>().ToList();
            Assert.That(spawnedNodes, Is.Not.Empty);
            Assert.That(spawnedNodes.All(node => node.CurrentPipeLayer == AtmosPipeLayer.Secondary),
                "The placed duct's plumbing nodes are not all on the Secondary layer.");

            var spawnedNode = spawnedNodes.Single();
            using (Assert.EnterMultipleScope())
            {
                foreach (var (secondaryNeighbor, primaryNeighbor) in neighbors)
                {
                    var secondaryNode = SEntMan.GetComponent<NodeContainerComponent>(secondaryNeighbor).Nodes.Values
                        .OfType<PlumbingNode>().Single();
                    var primaryNode = SEntMan.GetComponent<NodeContainerComponent>(primaryNeighbor).Nodes.Values
                        .OfType<PlumbingNode>().Single();
                    Assert.That(spawnedNode.NodeGroup, Is.SameAs(secondaryNode.NodeGroup),
                        "The placed duct did not join the Secondary duct next to it.");
                    Assert.That(spawnedNode.NodeGroup, Is.Not.SameAs(primaryNode.NodeGroup),
                        "The placed duct joined the Primary duct next to it.");
                }
            }
        });
    }

    private async Task SelectRpldRecipeAndMode(EntityUid rpldUid, string basePrototype, RpdMode targetMode)
    {
        ProtoId<RCDPrototype> settingId = default;
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<RCDComponent>(rpldUid);
            settingId = component.AvailablePrototypes
                .Single(id => ProtoMan.Index(id).Prototype == basePrototype);
        });
        await SetRpldRecipeAndMode(rpldUid, settingId, targetMode);
    }

    [Test]
    public async Task RpldPlacesPerpendicularStraightDuctOnSameTile()
    {
        var rpld = await PlaceInHands(RpldPrototype);
        var rpldUid = ToServer(rpld);
        await SelectRpldRecipeAndMode(rpldUid, "PlumbingDuctStraight", RpdMode.Primary);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        EntityUid existing = default;
        await Server.WaitPost(() =>
        {
            existing = SEntMan.SpawnEntity("PlumbingDuctStraight", tile);
            Transform.SetLocalRotation(existing, Angle.FromDegrees(90));
        });
        await RunTicks(3);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, tile);

        await Server.WaitAssertion(() =>
        {
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == "PlumbingDuctStraight")
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1),
                "The RPLD should place a perpendicular straight duct on a tile that already has one.");
            Assert.That(SEntMan.EntityExists(existing), Is.True,
                "The existing perpendicular duct must stay when the new duct does not overlap it.");
        });
    }

    [Test]
    public async Task RpldRejectsOverlappingDuctOnSameLayer()
    {
        var rpld = await PlaceInHands(RpldPrototype);
        var rpldUid = ToServer(rpld);
        await SelectRpldRecipeAndMode(rpldUid, "PlumbingDuctStraight", RpdMode.Primary);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        await Server.WaitPost(() => SEntMan.SpawnEntity("PlumbingDuctBend", tile));
        await RunTicks(3);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, tile);

        await Server.WaitAssertion(() =>
        {
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == "PlumbingDuctStraight")
                .ToList();
            Assert.That(added, Is.Empty,
                "The RPLD should not place a duct whose pipe direction overlaps an anchored duct on the same layer.");
        });
    }

}
