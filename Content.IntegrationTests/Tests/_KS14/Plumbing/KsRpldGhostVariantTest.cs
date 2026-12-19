#nullable enable
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._Starlight.RCD;
using Content.IntegrationTests.Tests._KS14.RCD;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     When the RPLD ghost switches to another pipe layer's variant, it becomes a full client entity of that variant's
///         prototype, as the first ghost is, not an empty entity with bare textures.
/// </summary>
[TestFixture]
public sealed class KsRpldGhostVariantTest : InteractionTest
{
    private static readonly EntProtoId RpldPrototype = "RPLD";
    private const string PlumbingDuctsCategory = "PlumbingDucts";

    [Test]
    public async Task LayerVariantGhostIsARealEntityOfThePrototype()
    {
        var rpld = await PlaceInHands(RpldPrototype);
        var rpldUid = ToServer(rpld);
        EntProtoId variant = default;
        ProtoId<RCDPrototype> recipe = default;

        await Server.WaitPost(() =>
        {
            var recipeId = SEntMan.GetComponent<RCDComponent>(rpldUid).AvailablePrototypes
                .First(id => ProtoMan.Index(id) is { HasLayers: true, Prototype: not null, Category: PlumbingDuctsCategory });
            variant = KsRcdTestHelpers.GetLayerVariant(ProtoMan, new EntProtoId(ProtoMan.Index(recipeId).Prototype!), AtmosPipeLayer.Secondary);
            KsRcdTestHelpers.SelectRecipe(SEntMan, rpldUid, recipeId);
            recipe = recipeId;
            KsRcdTestHelpers.SwitchToMode(SEntMan, SPlayer, rpldUid, RpdMode.Secondary);
        });

        await RunTicks(5);
        // In game the ghost's validity check refreshes the client's cached recipe every frame; a headless client has no mouse.
        await Client.WaitPost(() =>
        {
            var clientRpld = ToClient(rpldUid);
            CEntMan.System<RCDSystem>().UpdateCachedPrototype(clientRpld, CEntMan.GetComponent<RCDComponent>(clientRpld));
        });

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);
        await RunTicks(10);

        var placementManager = (PlacementManager)Client.ResolveDependency<IPlacementManager>();
        await Client.WaitAssertion(() =>
        {
            Assert.That(placementManager.CurrentMode, Is.InstanceOf<AlignRPDAtmosPipeLayers>(), "The RPLD should be placing with the layered mode.");

            // The layered mode picks the layer from the mouse and the RPLD's mode, then rebuilds the ghost. A headless
            // client has no mouse over the world, so run that last step (private) directly.
            var updatePlacer = typeof(AlignRPDAtmosPipeLayers).GetMethod("UpdatePlacer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(updatePlacer, Is.Not.Null, "AlignRPDAtmosPipeLayers.UpdatePlacer was renamed or removed.");
            updatePlacer!.Invoke(placementManager.CurrentMode, [AtmosPipeLayer.Secondary]);

            Assert.That(placementManager.CurrentPlacementOverlayEntity, Is.Not.Null, "There is no ghost.");
            var ghost = placementManager.CurrentPlacementOverlayEntity!.Value;
            Assert.That(CEntMan.GetComponent<MetaDataComponent>(ghost).EntityPrototype?.ID, Is.EqualTo(variant.Id),
                $"The ghost should be a real entity of the layer variant's prototype.");
            Assert.That(placementManager.CurrentPermission?.EntityType, Is.EqualTo(variant.Id));
            Assert.That(placementManager.CurrentPrototype?.ID, Is.EqualTo(variant.Id));

            // A fresh spawn of the variant is what the ghost should look like.
            var reference = CEntMan.Spawn(variant.Id);
            var ghostSprite = CEntMan.GetComponent<SpriteComponent>(ghost);
            var referenceSprite = CEntMan.GetComponent<SpriteComponent>(reference);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ghostSprite.NoRotation, Is.EqualTo(referenceSprite.NoRotation), "NoRotation differs from the prototype's.");
                Assert.That(ghostSprite.Offset, Is.EqualTo(referenceSprite.Offset), "The sprite offset differs from the prototype's.");
                Assert.That(ghostSprite.AllLayers.Count(), Is.EqualTo(referenceSprite.AllLayers.Count()), "The layer count differs from the prototype's.");
                var ghostLayers = ghostSprite.AllLayers.ToList();
                var referenceLayers = referenceSprite.AllLayers.ToList();
                for (var i = 0; i < Math.Min(ghostLayers.Count, referenceLayers.Count); i++)
                {
                    Assert.That(ghostLayers[i].Color, Is.EqualTo(referenceLayers[i].Color), $"Layer {i} colour differs from the prototype's.");
                }
            }

            CEntMan.DeleteEntity(reference);
            placementManager.Clear();
        });
    }
}
