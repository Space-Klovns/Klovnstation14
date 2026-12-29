#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     Every plumbing device the RPLD builds in layer variants exists on each layer, joins only same-layer plumbing,
///     and the RPLD gets layer mode switching without giving ordinary RCDs layer UI.
/// </summary>
[TestFixture]
[TestOf(typeof(PlumbingNode))]
public sealed class KsRpldPipeLayerTests : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId RpldPrototype = "RPLD";
    private static readonly EntProtoId RcdPrototype = "RCD";
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId DuctPrototype = "PlumbingDuctStraight";
    private static readonly LocId SwitchModeKey = "rcd-verb-switch-mode";

    private static readonly AtmosPipeLayer[] Layers = [AtmosPipeLayer.Primary, AtmosPipeLayer.Secondary, AtmosPipeLayer.Tertiary];

    private List<EntProtoId> LayeredDevices()
    {
        var server = Pair.Server;
        var factory = server.EntMan.ComponentFactory;
        Assert.That(server.ProtoMan.Index(RpldPrototype).TryComp<RCDComponent>(out var rpld, factory),
            "The RPLD has no RCD component.");

        var layered = rpld!.AvailablePrototypes
            .Select(setting => server.ProtoMan.Index(setting))
            .Where(setting => setting.HasLayers && setting.Prototype != null)
            .Select(setting => new EntProtoId(setting.Prototype!))
            .Distinct()
            .ToList();

        bool HasVariants(EntProtoId device) =>
            server.ProtoMan.Index(device).TryComp<AtmosPipeLayersComponent>(out _, factory) &&
            server.ProtoMan.TryGetVariantCollection<EntityPrototype>(server.ProtoMan.Index(device), out _);

        var withoutVariants = layered.Where(device => !HasVariants(device)).Select(device => device.Id).ToHashSet();
        Assert.That(withoutVariants, Is.Empty, "These RPLD devices take a layer but name no layer variants.");

        var devices = layered.Where(HasVariants).ToList();
        Assert.That(devices, Is.Not.Empty, "The RPLD offers nothing on layers.");
        return devices;
    }

    [Test]
    public async Task EachLayeredDeviceHasAPrototypeOnEveryLayer()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            var factory = server.EntMan.ComponentFactory;

            using (Assert.EnterMultipleScope())
            {
                foreach (var device in LayeredDevices())
                {
                    Assert.That(server.ProtoMan.Index(device).TryComp<AtmosPipeLayersComponent>(out _, factory),
                        $"{device} has no pipe layers.");
                    Assert.That(server.ProtoMan.TryGetVariantCollection<EntityPrototype>(server.ProtoMan.Index(device), out var layerPrototypes),
                        $"{device} has no layer variants.");
                    var variants = layerPrototypes!;

                    foreach (var layer in Layers)
                    {
                        Assert.That((int)layer, Is.LessThan(variants.Count),
                            $"{device} has no prototype for its {layer} layer, so the RPLD builds it on the primary one.");
                        if ((int)layer >= variants.Count)
                            continue;

                        var layerPrototype = variants[(int)layer];
                        Assert.That(server.ProtoMan.Index(layerPrototype).TryComp<AtmosPipeLayersComponent>(out var layerPipeLayers, factory));
                        Assert.That(layerPipeLayers!.CurrentPipeLayer, Is.EqualTo(layer), $"{layerPrototype} isn't on the {layer} layer.");
                    }
                }
            }
        });
    }

    /// <summary>
    ///     A recipe that doesn't say it has layers builds on the primary one, whatever layer the player picked.
    /// </summary>
    [Test]
    public async Task EveryDeviceWithLayerVariantsCanBeBuiltOnThem()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            Assert.That(server.ProtoMan.Index(RpldPrototype).TryComp<RCDComponent>(out var rpld, server.EntMan.ComponentFactory));

            using (Assert.EnterMultipleScope())
            {
                foreach (var setting in rpld!.AvailablePrototypes.Select(id => server.ProtoMan.Index(id)))
                {
                    if (setting.Prototype == null || !server.ProtoMan.TryGetVariantCollection<EntityPrototype>(server.ProtoMan.Index(new EntProtoId(setting.Prototype)), out _))
                        continue;

                    Assert.That(setting.HasLayers, $"The RPLD builds {setting.ID} on the primary layer only: its recipe lost hasLayers.");
                }
            }
        });
    }

    /// <summary>
    ///     A plumbing device on a layer joins the duct on its own layer and not one on another, sharing its tile.
    /// </summary>
    [Test]
    public async Task EachLayerConnectsOnlyToItsOwnLayer()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var placed = new List<(string Name, AtmosPipeLayer Layer, EntityUid Device, EntityUid SameLayerPipe, EntityUid OtherLayerPipe)>();

        await server.WaitPost(() =>
        {
            var factory = server.EntMan.ComponentFactory;
            var devices = LayeredDevices();
            var ductProto = server.ProtoMan.Index(DuctPrototype);
            Assert.That(server.ProtoMan.TryGetVariantCollection<EntityPrototype>(ductProto, out var ductVariants),
                "The plumbing straight duct has no layer variants.");
            var ductLayerPrototypes = ductVariants!;
            Assert.That(ductLayerPrototypes, Has.Count.EqualTo(Layers.Length));

            // One unbroken floor, so the grid doesn't split between the devices.
            for (var floorX = 0; floorX < 2 * devices.Count * Layers.Length; floorX++)
            for (var floorY = -1; floorY <= 0; floorY++)
                mapSystem.SetTile(grid, new Vector2i(floorX, floorY), testMap.Tile.Tile);

            var x = 0;
            foreach (var device in devices)
            {
                if (!server.ProtoMan.Index(device).TryComp<AtmosPipeLayersComponent>(out _, factory)
                    || !server.ProtoMan.TryGetVariantCollection<EntityPrototype>(server.ProtoMan.Index(device), out var layerPrototypes))
                    continue;
                var variants = layerPrototypes!;

                for (var layerIndex = 0; layerIndex < Layers.Length; layerIndex++, x += 2)
                {
                    EntityCoordinates At(int y) => mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(x, y));

                    if (layerIndex >= variants.Count)
                        continue;

                    var layer = Layers[layerIndex];
                    var layerPrototype = variants[layerIndex];
                    var deviceUid = server.EntMan.SpawnAtPosition(layerPrototype, At(0), Angle.Zero);
                    var sameLayerPipe = server.EntMan.SpawnAtPosition(ductLayerPrototypes[layerIndex], At(-1), Angle.Zero);
                    var otherLayerPipe = server.EntMan.SpawnAtPosition(ductLayerPrototypes[(layerIndex + 1) % ductLayerPrototypes.Count], At(-1), Angle.Zero);
                    placed.Add((layerPrototype.Id, layer, deviceUid, sameLayerPipe, otherLayerPipe));
                }
            }
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var checkedLayers = new HashSet<AtmosPipeLayer>();
            var skipped = new List<string>();
            using (Assert.EnterMultipleScope())
            {
                foreach (var (name, layer, deviceUid, sameLayerPipe, otherLayerPipe) in placed)
                {
                    // A device with nothing facing south has nothing to prove against the pipes laid there.
                    var deviceNode = server.EntMan.GetComponent<NodeContainerComponent>(deviceUid).Nodes.Values
                        .OfType<PlumbingNode>()
                        .FirstOrDefault(node => (node.CurrentPipeDirection & PipeDirection.South) != 0);
                    if (deviceNode == null)
                    {
                        skipped.Add(name);
                        continue;
                    }

                    var sameNode = server.EntMan.GetComponent<NodeContainerComponent>(sameLayerPipe).Nodes.Values.OfType<PlumbingNode>().Single();
                    var otherNode = server.EntMan.GetComponent<NodeContainerComponent>(otherLayerPipe).Nodes.Values.OfType<PlumbingNode>().Single();
                    Assert.That(deviceNode.CurrentPipeLayer, Is.EqualTo(layer),
                        $"{name}'s node is on {deviceNode.CurrentPipeLayer}, not {layer}.");
                    Assert.That(sameNode.CurrentPipeLayer, Is.EqualTo(layer));
                    Assert.That(otherNode.CurrentPipeLayer, Is.Not.EqualTo(layer));
                    Assert.That(deviceNode.NodeGroup, Is.SameAs(sameNode.NodeGroup), $"{name} didn't join the duct on its own layer.");
                    Assert.That(deviceNode.NodeGroup, Is.Not.SameAs(otherNode.NodeGroup), $"{name} joined a duct on another layer.");
                    checkedLayers.Add(layer);
                }
            }

            // Whether a device faces south doesn't depend on its layer, so a device is either checked or skipped on all of them.
            Assert.That(checkedLayers, Is.EquivalentTo(Layers),
                $"Some layers were never checked, so this proved nothing for them. Skipped (nothing facing south): {string.Join(", ", skipped)}.");
            Assert.That(skipped.Count % Layers.Length, Is.Zero, $"A device was skipped on some layers only: {string.Join(", ", skipped)}.");
            Assert.That(placed, Has.Count.GreaterThan(skipped.Count), "Every device was skipped, so this proved nothing.");
        });
    }

    [Test]
    public async Task PlainRcdGetsNoLayerModeVerbsButRpldGetsThem()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid rcd = default;
        EntityUid rpld = default;
        EntityUid user = default;

        await server.WaitPost(() =>
        {
            user = server.EntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            rcd = server.EntMan.SpawnAtPosition(RcdPrototype, testMap.GridCoords.Offset(new Vector2(1f, 0f)));
            rpld = server.EntMan.SpawnAtPosition(RpldPrototype, testMap.GridCoords.Offset(new Vector2(-1f, 0f)));
        });

        await server.WaitAssertion(() =>
        {
            var localization = server.ResolveDependency<ILocalizationManager>();
            var switchText = localization.GetString(SwitchModeKey);

            var rcdComponent = server.EntMan.GetComponent<RCDComponent>(rcd);
            var rpldComponent = server.EntMan.GetComponent<RCDComponent>(rpld);
            Assert.That(rcdComponent.IsRpd || rcdComponent.IsRPLD, Is.False, "A plain RCD must not be an RPD or RPLD.");
            Assert.That(rpldComponent.IsRPLD, Is.True, "The RPLD must be an RPLD.");

            var rcdVerbs = new GetVerbsEvent<UtilityVerb>(user, rcd, null, null,
                canInteract: true, canComplexInteract: true, canAccess: true, new List<VerbCategory>());
            server.EntMan.EventBus.RaiseLocalEvent(rcd, rcdVerbs, true);
            Assert.That(rcdVerbs.Verbs.Any(verb => verb.Text == switchText), Is.False,
                "The plain RCD must not get the layer mode verb.");

            var rpldVerbs = new GetVerbsEvent<UtilityVerb>(user, rpld, null, null,
                canInteract: true, canComplexInteract: true, canAccess: true, new List<VerbCategory>());
            server.EntMan.EventBus.RaiseLocalEvent(rpld, rpldVerbs, true);
            var switchVerb = rpldVerbs.Verbs.FirstOrDefault(verb => verb.Text == switchText);
            Assert.That(switchVerb, Is.Not.Null, "The RPLD has no layer mode verb.");

            var before = rpldComponent.CurrentMode;
            switchVerb!.Act!.Invoke();
            Assert.That(rpldComponent.CurrentMode, Is.Not.EqualTo(before), "The RPLD mode verb did not switch the mode.");
            Assert.That(rcdComponent.CurrentMode, Is.EqualTo(RpdMode.Free), "The plain RCD's mode must stay unchanged.");
        });
    }
}
