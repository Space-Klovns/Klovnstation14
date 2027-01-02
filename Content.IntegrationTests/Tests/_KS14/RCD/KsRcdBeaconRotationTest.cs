#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client.RCD;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using Robust.Client.Placement;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.RCD;

/// <summary>
///     Whatever way the placement ghost is turned, the chemical beacon it builds faces that way.
/// </summary>
[TestFixture]
[TestOf(typeof(RCDConstructionGhostSystem))]
public sealed class KsRcdBeaconRotationTest : InteractionTest
{
    private static readonly EntProtoId Rpld = "RPLD";
    private static readonly EntProtoId Beacon = "KsPlumbingTeleporterBeacon";

    [Test]
    public async Task BeaconFacesTheGhostsDirection()
    {
        var rpld = await PlaceInHands(Rpld);
        var rpldUid = ToServer(rpld);

        await Server.WaitPost(() =>
            KsRcdTestHelpers.SelectRecipe(SEntMan, rpldUid, KsRcdTestHelpers.FindRecipe(SEntMan, ProtoMan, rpldUid, Beacon)));
        await RunTicks(5);
        // In game the ghost's validity check refreshes the client's cached recipe every frame; a headless client has no mouse.
        await Client.WaitPost(() =>
        {
            var clientRpld = ToClient(rpldUid);
            CEntMan.System<RCDSystem>().UpdateCachedPrototype(clientRpld, CEntMan.GetComponent<RCDComponent>(clientRpld));
        });
        await RunTicks(5);

        var placementManager = (PlacementManager)Client.ResolveDependency<IPlacementManager>();
        // Taken once: the player turns to face what it builds, which would turn offsets relative to it.
        var origin = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;

        (Direction Direction, Vector2 Offset)[] cases =
        [
            (Direction.East, new Vector2(1, 0)),
            (Direction.North, new Vector2(0, 1)),
            (Direction.West, new Vector2(-1, 0)),
            (Direction.South, new Vector2(0, -1)),
        ];

        foreach (var (direction, offset) in cases)
        {
            var coordinates = origin.Offset(offset);
            var netCoordinates = SEntMan.GetNetCoordinates(coordinates);
            await SetTile(PlatingRCD, netCoordinates, MapData.Grid);
            await Client.WaitPost(() => placementManager.Direction = direction);
            await RunTicks(5);

            await Client.WaitAssertion(() =>
            {
                Assert.That(placementManager.CurrentMode, Is.InstanceOf<AlignRCDConstruction>(), "the beacon's ghost mode changed");
                Assert.That(placementManager.Direction, Is.EqualTo(direction), "the ghost turned by itself");
            });

            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.GetComponent<RCDComponent>(rpldUid).ConstructionDirection, Is.EqualTo(direction),
                    "the server never heard of the ghost turning"));

            var before = await BeaconsOnServer();

            await Interact(null, netCoordinates);
            await RunTicks(5);
            var built = (await BeaconsOnServer()).Except(before).ToArray();

            Assert.That(built, Has.Length.EqualTo(1), $"no beacon was built facing {direction}");
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.GetComponent<TransformComponent>(built[0]).LocalRotation.GetCardinalDir(), Is.EqualTo(direction)));
        }

        await Client.WaitPost(() => placementManager.Clear());
    }

    private async Task<EntityUid[]> BeaconsOnServer()
    {
        var beacons = Array.Empty<EntityUid>();
        await Server.WaitPost(() => beacons = SEntMan.GetEntities()
            .Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == Beacon.Id)
            .ToArray());
        return beacons;
    }
}
