#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Atmos.Piping;
using Content.Shared._Starlight.Atmos;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     A plumbing machine shows a disconnected duct stub on each side its prototype has a plumbing node on, and no others,
///     from the moment it exists on the client, before any server data. A placement ghost is such an entity.
/// </summary>
[TestFixture]
public sealed class KsPlumbingGhostConnectorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId TankPrototype = "PlumbingTank";

    private static readonly PipeDirection[] CardinalDirections =
        [PipeDirection.North, PipeDirection.South, PipeDirection.East, PipeDirection.West];

    private PipeDirection GetPlumbingNodeDirections(string prototypeId)
    {
        var directions = PipeDirection.None;
        foreach (var node in Client.System<KsPipeNodePrototypeSystem>().GetPrototypeNodes(prototypeId))
        {
            if (node.Kind == PipeNodeKind.Plumbing)
                directions |= node.Direction;
        }

        return directions;
    }

    private void AssertStubs(Entity<SpriteComponent> entity, string prototypeId, PipeDirection expected, int pipeLayerIndex)
    {
        var spriteSystem = Client.System<SpriteSystem>();
        var rsiSuffix = pipeLayerIndex == 0 ? "" : $"_alt{pipeLayerIndex}";
        var offset = Client.EntMan.GetComponent<PlumbingConnectorAppearanceComponent>(entity).Offset;

        foreach (var direction in CardinalDirections)
        {
            var found = spriteSystem.LayerMapTryGet(entity.AsNullable(), direction + "Connection", out var index, false);
            Assert.That(found && entity.Comp[index].Visible, Is.EqualTo(expected.HasDirection(direction)),
                $"{prototypeId}: the {direction} duct stub should be {(expected.HasDirection(direction) ? "shown" : "absent")}.");

            if (!found || !expected.HasDirection(direction))
                continue;

            var layer = entity.Comp.LayerData[index];
            Assert.That(layer.State.Name, Is.EqualTo("ductConnector"), $"{prototypeId}: {direction} stub state.");
            Assert.That(layer.ActualRsi?.Path.CanonPath, Does.EndWith($"duct_connectors{rsiSuffix}.rsi"),
                $"{prototypeId}: {direction} stub art should be that of pipe layer {pipeLayerIndex}.");
            Assert.That((layer.Offset - direction.ToDirection().ToVec() * offset).Length(), Is.LessThan(0.0001f),
                $"{prototypeId}: {direction} stub should sit out from under the machine.");
        }
    }

    [Test]
    public async Task PlumbingMachineGhostShowsItsDuctStubs()
    {
        var placementManager = (PlacementManager)Client.ResolveDependency<IPlacementManager>();

        await Client.WaitPost(() => placementManager.BeginPlacing(new PlacementInformation
        {
            EntityType = TankPrototype,
            PlacementOption = "SnapgridCenter",
        }));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var expected = GetPlumbingNodeDirections(TankPrototype);
            Assert.That(expected, Is.Not.EqualTo(PipeDirection.None), $"{TankPrototype} has no plumbing nodes to test with.");

            Assert.That(placementManager.CurrentPlacementOverlayEntity, Is.Not.Null, "Placing did not create a ghost.");
            var ghostUid = placementManager.CurrentPlacementOverlayEntity!.Value;
            AssertStubs((ghostUid, Client.EntMan.GetComponent<SpriteComponent>(ghostUid)), TankPrototype, expected, 0);

            placementManager.Clear();
        });
    }

    /// <summary>
    ///     Every plumbing machine, whichever pipe layer variant, shows stubs on exactly its node sides, in its layer's art.
    /// </summary>
    [Test]
    public async Task EveryPlumbingMachineShowsItsDuctStubs()
    {
        await Client.WaitAssertion(() =>
        {
            var factory = Client.EntMan.ComponentFactory;
            var checkedMachines = 0;

            using (Assert.EnterMultipleScope())
            {
                foreach (var prototype in Client.ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract
                        || !prototype.TryGetComponent<PlumbingConnectorAppearanceComponent>(out _, factory)
                        || !prototype.TryGetComponent<AtmosPipeLayersComponent>(out var pipeLayers, factory))
                        continue;

                    var expected = GetPlumbingNodeDirections(prototype.ID);
                    if (expected == PipeDirection.None)
                        continue;

                    var uid = Client.EntMan.SpawnEntity(prototype.ID, MapCoordinates.Nullspace);
                    AssertStubs((uid, Client.EntMan.GetComponent<SpriteComponent>(uid)), prototype.ID, expected, (int)pipeLayers.CurrentPipeLayer);
                    Client.EntMan.DeleteEntity(uid);
                    checkedMachines++;
                }
            }

            Assert.That(checkedMachines, Is.GreaterThan(20), "Too few plumbing machines were checked.");
        });
    }
}
