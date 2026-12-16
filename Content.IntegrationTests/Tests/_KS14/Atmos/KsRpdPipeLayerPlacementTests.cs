#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Verbs;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The RPD builds the devices that gained layer variants onto their requested layer from the variant collection.
/// </summary>
[TestFixture]
public sealed class KsRpdPipeLayerPlacementTests : InteractionTest
{
    private static readonly EntProtoId RpdPrototype = "RPD";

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
                var expectedVariant = new EntProtoId($"{device.Id}{(layer == AtmosPipeLayer.Secondary ? "Alt1" : "Alt2")}");

                await Server.WaitPost(() =>
                {
                    var component = SEntMan.GetComponent<RCDComponent>(rpdUid);
                    var settingId = component.AvailablePrototypes
                        .Single(id => ProtoMan.Index(id).Prototype == device.Id);
                    SEntMan.EventBus.RaiseLocalEvent(rpdUid, new RCDSystemMessage(settingId));

                    var targetMode = layer == AtmosPipeLayer.Secondary ? RpdMode.Secondary : RpdMode.Tertiary;
                    for (var step = 0; step < 4 && component.CurrentMode != targetMode; step++)
                    {
                        var verbEvent = new GetVerbsEvent<UtilityVerb>(
                            SPlayer, rpdUid, null, null,
                            canInteract: true, canComplexInteract: true, canAccess: true,
                            new List<VerbCategory>());
                        SEntMan.EventBus.RaiseLocalEvent(rpdUid, verbEvent, true);
                        Assert.That(verbEvent.Verbs, Is.Not.Empty, "The RPD has no switch-mode verb.");
                        verbEvent.Verbs.First().Act!.Invoke();
                    }

                    Assert.That(component.CurrentMode, Is.EqualTo(targetMode), "Could not switch the RPD to the target mode.");
                });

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
}
