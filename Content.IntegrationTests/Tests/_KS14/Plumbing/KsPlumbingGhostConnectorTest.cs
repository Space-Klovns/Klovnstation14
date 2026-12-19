#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Atmos.Piping;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     A plumbing machine's placement ghost shows a duct stub on each side the machine connects on, and no others.
/// </summary>
[TestFixture]
public sealed class KsPlumbingGhostConnectorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId TankPrototype = "PlumbingTank";

    private static readonly PipeDirection[] CardinalDirections =
        [PipeDirection.North, PipeDirection.South, PipeDirection.East, PipeDirection.West];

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
            var expected = PipeDirection.None;
            foreach (var node in Client.System<KsPipeNodePrototypeSystem>().GetPrototypeNodes(TankPrototype))
            {
                if (node.Kind == PipeNodeKind.Plumbing)
                    expected |= node.Direction;
            }
            Assert.That(expected, Is.Not.EqualTo(PipeDirection.None), $"{TankPrototype} has no plumbing nodes to test with.");

            Assert.That(placementManager.CurrentPlacementOverlayEntity, Is.Not.Null, "Placing did not create a ghost.");
            var ghostUid = placementManager.CurrentPlacementOverlayEntity!.Value;
            var spriteSystem = Client.System<SpriteSystem>();
            var sprite = Client.EntMan.GetComponent<SpriteComponent>(ghostUid);

            foreach (var direction in CardinalDirections)
            {
                var hasStub = spriteSystem.LayerMapTryGet((ghostUid, sprite), "KsGhostDuctConnector" + direction, out var index, false)
                    && sprite[index].Visible;
                Assert.That(hasStub, Is.EqualTo(expected.HasDirection(direction)),
                    $"The {TankPrototype} ghost's {direction} duct stub should be {(expected.HasDirection(direction) ? "shown" : "absent")}.");
            }

            placementManager.Clear();
        });
    }
}
