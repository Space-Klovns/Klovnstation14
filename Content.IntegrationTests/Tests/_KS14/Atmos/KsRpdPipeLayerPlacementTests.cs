#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests._KS14.Rcd;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The RPD builds the devices that gained layer variants onto their requested layer from the variant collection.
/// </summary>
[TestFixture]
public sealed class KsRpdPipeLayerPlacementTests : InteractionTest
{
    private static readonly EntProtoId RpdPrototype = "RPD";

    [TestPrototypes]
    private const string DelayedPipePrototypes = @"
- type: rcd
  id: KsTestDelayedStraightPipe
  category: Piping
  sprite: /Textures/_Starlight/Interface/Radial/RPD/straight.png
  mode: ConstructObject
  prototype: GasPipeStraight
  cost: 1
  delay: 1
  rotation: User
  hasLayers: true
  fx: EffectRCDConstruct0

- type: entity
  id: KsTestDelayedRpd
  parent: RPD
  components:
  - type: RCD
    isRpd: true
    availablePrototypes:
    - KsTestDelayedStraightPipe
";

    private static readonly EntProtoId[] VariantDevices =
    [
        "GasVentPump",
        "GasFilter",
        "MolarMixer",
    ];

    private static readonly AtmosPipeLayer[] TestLayers =
    [
        AtmosPipeLayer.Secondary,
        AtmosPipeLayer.Tertiary,
    ];

    private static readonly EntProtoId StraightPipePrototype = "GasPipeStraight";

    // Declared in DelayedPipePrototypes.
    private readonly EntProtoId _delayedRpd = "KsTestDelayedRpd";

    private async Task SelectRpdRecipe(EntityUid rpdUid, EntProtoId prototype)
    {
        await Server.WaitPost(() =>
            KsRcdTestHelpers.SelectRecipe(SEntMan, rpdUid, KsRcdTestHelpers.FindRecipe(SEntMan, ProtoMan, rpdUid, prototype)));
    }

    private async Task SetRpdMode(EntityUid rpdUid, RpdMode targetMode)
    {
        await Server.WaitPost(() => KsRcdTestHelpers.SwitchToMode(SEntMan, SPlayer, rpdUid, targetMode));
    }

    [Test]
    public async Task RpdPlacesPerpendicularStraightPipeOnSameTile()
    {
        var rpd = await PlaceInHands(RpdPrototype);
        var rpdUid = ToServer(rpd);
        await SelectRpdRecipe(rpdUid, StraightPipePrototype);
        await SetRpdMode(rpdUid, RpdMode.Primary);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        EntityUid existing = default;
        await Server.WaitPost(() =>
        {
            existing = SEntMan.SpawnEntity(StraightPipePrototype, tile);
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
                    && meta.EntityPrototype?.ID == StraightPipePrototype.Id)
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1),
                "The RPD should place a perpendicular straight pipe on a tile that already has one.");
            Assert.That(SEntMan.EntityExists(existing), Is.True,
                "The existing perpendicular pipe must stay when the new pipe does not overlap it.");
        });
    }

    [Test]
    public async Task RpdPlacesStraightPipeOnDifferentLayerOnOccupiedTile()
    {
        var rpd = await PlaceInHands(RpdPrototype);
        var rpdUid = ToServer(rpd);
        await SelectRpdRecipe(rpdUid, StraightPipePrototype);
        await SetRpdMode(rpdUid, RpdMode.Secondary);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        EntityUid existing = default;
        await Server.WaitPost(() => existing = SEntMan.SpawnEntity(StraightPipePrototype, tile));
        await RunTicks(3);

        var secondaryPipe = KsRcdTestHelpers.GetLayerVariant(ProtoMan, StraightPipePrototype, AtmosPipeLayer.Secondary);
        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, tile);

        await Server.WaitAssertion(() =>
        {
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == secondaryPipe.Id)
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1),
                "The RPD should place a pipe on the Secondary layer even when the Primary layer is occupied.");
            Assert.That(SEntMan.GetComponent<AtmosPipeLayersComponent>(added[0]).CurrentPipeLayer,
                Is.EqualTo(AtmosPipeLayer.Secondary));
            Assert.That(SEntMan.EntityExists(existing), Is.True,
                "The Primary-layer pipe must stay when a Secondary-layer pipe is placed over it.");
        });
    }

    [Test]
    public async Task RpdReplacesOverlappingStraightPipeOnSameLayer()
    {
        var rpd = await PlaceInHands(RpdPrototype);
        var rpdUid = ToServer(rpd);
        await SelectRpdRecipe(rpdUid, StraightPipePrototype);
        await SetRpdMode(rpdUid, RpdMode.Primary);

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        EntityUid existing = default;
        await Server.WaitPost(() => existing = SEntMan.SpawnEntity(StraightPipePrototype, tile));
        await RunTicks(3);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, tile);

        await Server.WaitAssertion(() =>
        {
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == StraightPipePrototype.Id)
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1), "The RPD should replace an overlapping pipe on the same layer.");
            Assert.That(SEntMan.EntityExists(existing), Is.False,
                "The overlapping pipe should have been removed by the replacement.");
        });
    }

    /// <summary>
    ///     With the eye and the grid unrotated, a click toward the tile's north or east half builds on Secondary and
    ///         one toward its south or west half on Tertiary.
    /// </summary>
    [TestCase(0.4f, 0f, AtmosPipeLayer.Secondary)]
    [TestCase(0f, 0.4f, AtmosPipeLayer.Secondary)]
    [TestCase(-0.4f, 0f, AtmosPipeLayer.Tertiary)]
    [TestCase(0f, -0.4f, AtmosPipeLayer.Tertiary)]
    public async Task RpdFreeModePlacesOnGhostLayerAndSyncsEyeRotation(float clickX, float clickY, AtmosPipeLayer expectedLayer)
    {
        var rpd = await PlaceInHands(RpdPrototype);
        var rpdUid = ToServer(rpd);
        await SelectRpdRecipe(rpdUid, StraightPipePrototype);
        await SetRpdMode(rpdUid, RpdMode.Free);

        var tile = MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, new Vector2i(0, 1));
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);
        var click = new EntityCoordinates(tile.EntityId, tile.Position + new Vector2(clickX, clickY));

        await Client.WaitPost(() =>
        {
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new RPDEyeRotationEvent(rpd, 0f));
        });
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<RCDComponent>(rpdUid).LastKnownEyeRotation, Is.EqualTo(0f));
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<RCDComponent>(ToClient(rpdUid)).LastKnownEyeRotation, Is.EqualTo(0f),
                "The client must receive the eye rotation the server accepted so it can stop resending it.");
        });

        var expectedProto = KsRcdTestHelpers.GetLayerVariant(ProtoMan, StraightPipePrototype, expectedLayer);

        var before = new HashSet<EntityUid>();
        await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));
        await Interact(null, click);

        await Server.WaitAssertion(() =>
        {
            var added = SEntMan.GetEntities()
                .Where(uid => !before.Contains(uid)
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == expectedProto.Id)
                .ToList();
            Assert.That(added, Has.Count.EqualTo(1), $"RPD free mode should place {expectedProto} for a click at ({clickX}, {clickY}).");
            if (added.Count == 1)
                Assert.That(SEntMan.GetComponent<AtmosPipeLayersComponent>(added[0]).CurrentPipeLayer,
                    Is.EqualTo(expectedLayer));
        });
    }

    [Test]
    public async Task RpdBuildsLayerVariantsOnSecondaryAndTertiary()
    {
        var rpd = await PlaceInHands(RpdPrototype);
        var rpdUid = ToServer(rpd);

        // One distinct reachable tile per device and layer.
        var offsets = new[]
        {
            new Vector2(0, 1),
            new Vector2(1, 1),
            new Vector2(1, 0),
            new Vector2(1, -1),
            new Vector2(0, -1),
            new Vector2(-1, 0),
        };
        var tiles = offsets.Select(offset => Transform.WithEntityId(
            new EntityCoordinates(SPlayer, offset), MapData.Grid)).ToArray();
        foreach (var tile in tiles)
            await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);

        var built = 0;
        foreach (var device in VariantDevices)
        {
            foreach (var layer in TestLayers)
            {
                var tile = tiles[built];
                var expectedVariant = KsRcdTestHelpers.GetLayerVariant(ProtoMan, device, layer);

                await SelectRpdRecipe(rpdUid, device);
                await SetRpdMode(rpdUid, KsRcdTestHelpers.ModeForLayer(layer));

                var before = new HashSet<EntityUid>();
                await Server.WaitPost(() => before.UnionWith(SEntMan.GetEntities()));

                await Interact(null, tile);

                await Server.WaitAssertion(() =>
                {
                    var matches = SEntMan.GetEntities()
                        .Where(uid => !before.Contains(uid)
                                      && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var metadata)
                                      && metadata.EntityPrototype?.ID == expectedVariant.Id)
                        .ToList();
                    Assert.That(matches, Has.Count.EqualTo(1),
                        $"{device} on the {layer} layer should spawn {expectedVariant}.");
                    if (matches.Count == 1)
                    {
                        var layers = SEntMan.GetComponent<AtmosPipeLayersComponent>(matches[0]);
                        Assert.That(layers.CurrentPipeLayer, Is.EqualTo(layer),
                            $"{expectedVariant} was spawned on {layers.CurrentPipeLayer}, not {layer}.");
                    }
                });

                built++;
            }
        }
    }

    [Test]
    public async Task RpdCarriesLayerWithDelayedOperation()
    {
        var rpd = await PlaceInHands(_delayedRpd);
        var rpdUid = ToServer(rpd);
        await SelectRpdRecipe(rpdUid, StraightPipePrototype);

        var north = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        var south = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, -1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(north), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(south), MapData.Grid);

        await SetRpdMode(rpdUid, RpdMode.Secondary);
        await Interact(null, north, awaitDoAfters: false);

        // Start a second operation on Primary while the first is still running; the first must keep its own layer.
        await SetRpdMode(rpdUid, RpdMode.Primary);
        await Interact(null, south, awaitDoAfters: false);
        await AwaitDoAfters(maxExpected: 2);

        var secondaryPipe = KsRcdTestHelpers.GetLayerVariant(ProtoMan, StraightPipePrototype, AtmosPipeLayer.Secondary);

        await Server.WaitAssertion(() =>
        {
            var northPipes = SEntMan.GetEntities()
                .Where(uid => SEntMan.TryGetComponent<TransformComponent>(uid, out var xform)
                    && xform.ParentUid == MapData.Grid.Owner
                    && xform.Anchored
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == secondaryPipe.Id
                    && MapSystem.TileIndicesFor(MapData.Grid, MapData.Grid.Comp, xform.Coordinates) == new Vector2i(0, 1))
                .ToList();
            Assert.That(northPipes, Has.Count.EqualTo(1),
                "The delayed operation started on Secondary should place a Secondary pipe even after another operation used Primary.");
            Assert.That(SEntMan.GetComponent<AtmosPipeLayersComponent>(northPipes[0]).CurrentPipeLayer,
                Is.EqualTo(AtmosPipeLayer.Secondary));

            var southPipes = SEntMan.GetEntities()
                .Where(uid => SEntMan.TryGetComponent<TransformComponent>(uid, out var xform)
                    && xform.ParentUid == MapData.Grid.Owner
                    && xform.Anchored
                    && SEntMan.TryGetComponent<MetaDataComponent>(uid, out var meta)
                    && meta.EntityPrototype?.ID == StraightPipePrototype.Id
                    && MapSystem.TileIndicesFor(MapData.Grid, MapData.Grid.Comp, xform.Coordinates) == new Vector2i(0, -1))
                .ToList();
            Assert.That(southPipes, Has.Count.EqualTo(1), "The delayed Primary operation should place a Primary pipe.");
        });
    }

}
