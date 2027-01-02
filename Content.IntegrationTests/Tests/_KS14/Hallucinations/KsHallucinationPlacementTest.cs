#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     Where a client puts what its player alone perceives. The view bounds are the test's own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsHallucinationPlacementSystem))]
public sealed class KsHallucinationPlacementTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const int FloorRadius = 7;
    private const int Searches = 100;

    private readonly EntProtoId _wall = "WallSolid";

    [Test]
    public async Task OnlyFreeFloorWithinTheRing()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);

        // Every third column is wall, and every third one lattice.
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var lattice = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Lattice"].TileId);
            for (var x = -FloorRadius; x <= FloorRadius; x++)
            {
                for (var y = -FloorRadius; y <= FloorRadius; y++)
                {
                    if (Column(x) == 1)
                        SEntMan.SpawnEntity(_wall, new EntityCoordinates(Zone.Grid, new Vector2(x + 0.5f, y + 0.5f)));
                    else if (Column(x) == 2)
                        mapSystem.SetTile(Zone.Grid, new Vector2i(x, y), lattice);
                }
            }
        });
        await SpawnAsync(At(Zone), ServerSession);

        var placement = new KsHallucinationPlacement { MinDistance = 2.5f, MaxDistance = 4.5f };
        var offsets = await SearchAsync(placement, viewHalfSize: 100f);

        Assert.That(offsets, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var offset in offsets)
            {
                Assert.That(Column((int)System.MathF.Round(offset.X)), Is.Zero, $"on a wall or lattice at {offset}");
                Assert.That(offset.Length(), Is.InRange(placement.MinDistance, placement.MaxDistance), $"off the ring at {offset}");
            }
        });

        static int Column(int x) => (x % 3 + 3) % 3;
    }

    [Test]
    public async Task SealedRoomHasNowhere()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, 1);
        await Server.WaitPost(() =>
        {
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    if (x != 0 || y != 0)
                        SEntMan.SpawnEntity(_wall, new EntityCoordinates(Zone.Grid, new Vector2(x + 0.5f, y + 0.5f)));
                }
            }
        });
        await SpawnAsync(At(Zone), ServerSession);

        var offsets = await SearchAsync(new KsHallucinationPlacement { MinDistance = 0.5f, MaxDistance = 3f }, viewHalfSize: 100f);

        Assert.That(offsets, Is.Empty);
    }

    [Test]
    public async Task VisibilityFollowsTheScreen()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        await SpawnAsync(At(Zone), ServerSession);

        var inView = await SearchAsync(Placement(KsHallucinationVisibility.InView, 1f), viewHalfSize: 2.5f);
        var outOfView = await SearchAsync(Placement(KsHallucinationVisibility.OutOfView, 1f), viewHalfSize: 2.5f);

        Assert.Multiple(() =>
        {
            Assert.That(inView, Is.Not.Empty);
            Assert.That(outOfView, Is.Not.Empty);

            foreach (var offset in inView)
            {
                Assert.That(Furthest(offset), Is.LessThanOrEqualTo(2f), $"at the edge of the screen or off it: {offset}");
            }

            foreach (var offset in outOfView)
            {
                Assert.That(Furthest(offset), Is.GreaterThan(3f), $"at the edge of the screen or on it: {offset}");
            }
        });

        static float Furthest(Vector2 offset) => System.MathF.Max(System.MathF.Abs(offset.X), System.MathF.Abs(offset.Y));
    }

    [Test]
    public async Task VisibilityFollowsTheWalls()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        await Server.WaitPost(() =>
        {
            for (var y = -FloorRadius; y <= FloorRadius; y++)
            {
                SEntMan.SpawnEntity(_wall, new EntityCoordinates(Zone.Grid, new Vector2(2.5f, y + 0.5f)));
            }
        });
        await SpawnAsync(At(Zone), ServerSession);

        var inView = await SearchAsync(Placement(KsHallucinationVisibility.InView, 3f), viewHalfSize: 100f);
        var outOfView = await SearchAsync(Placement(KsHallucinationVisibility.OutOfView, 3f), viewHalfSize: 100f);

        Assert.Multiple(() =>
        {
            Assert.That(inView, Is.Not.Empty);
            Assert.That(outOfView, Is.Not.Empty);

            foreach (var offset in inView)
            {
                Assert.That(offset.X, Is.LessThan(2f), $"in view behind a wall: {offset}");
            }

            foreach (var offset in outOfView)
            {
                Assert.That(offset.X, Is.GreaterThan(2f), $"out of view in plain sight: {offset}");
            }
        });
    }

    private static KsHallucinationPlacement Placement(KsHallucinationVisibility visibility, float minDistance)
        => new() { MinDistance = minDistance, MaxDistance = 5f, Visibility = visibility };

    /// <summary>
    ///     Searches many times on the client, with a square screen around the player, and returns where each find is
    ///         from the player.
    /// </summary>
    private async Task<List<Vector2>> SearchAsync(KsHallucinationPlacement placement, float viewHalfSize)
    {
        await Pair.RunTicksSync(5);

        var offsets = new List<Vector2>();
        await Client.WaitPost(() =>
        {
            var placementSystem = CEntMan.System<KsHallucinationPlacementSystem>();
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            var playerUid = Client.Session!.AttachedEntity!.Value;
            var playerPosition = transformSystem.GetWorldPosition(playerUid);
            var viewBounds = new Box2Rotated(Box2.CenteredAround(playerPosition, new Vector2(viewHalfSize * 2f)));

            for (var search = 0; search < Searches; search++)
            {
                if (placementSystem.TryFindPosition(playerUid, placement, viewBounds, out var coordinates))
                    offsets.Add(transformSystem.ToMapCoordinates(coordinates).Position - playerPosition);
            }
        });

        return offsets;
    }
}
