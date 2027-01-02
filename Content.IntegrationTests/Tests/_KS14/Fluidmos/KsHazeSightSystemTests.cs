#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     When anything is hidden at all, and how a look is kept. <see cref="KsHazeSightTests"/> has what then shows.
/// </summary>
[TestOf(typeof(KsHazeSightSystem))]
public sealed class KsHazeSightSystemTests : KsHazeSightTestBase
{
    /// <summary>
    ///     These all take away the darkness behind walls, so there is nothing to give away.
    /// </summary>
    [Test]
    public async Task NothingIsHiddenWhileTheEngineHidesNothing()
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        var eye = await CreateEye(room, Outside, Vector2i.Up);
        var gridUid = Pair.ToClientUid(room.Owner);
        await Pair.Client.WaitAssertion(() =>
        {
            var lightManager = Pair.Client.ResolveDependency<ILightManager>();
            var mapUid = Pair.Client.System<SharedMapSystem>().GetMapOrInvalid(eye.Position.MapId);
            var mapComponent = Pair.Client.EntMan.GetComponent<MapComponent>(mapUid);
            Assert.That(IsHidden(), "precondition: something is hidden");

            var toggles = new Dictionary<string, Action<bool>>
            {
                ["the eye draws no light"] = value => eye.DrawLight = value,
                ["lighting is off"] = value => lightManager.Enabled = value,
                ["field of view is off"] = value => lightManager.DrawHardFov = value,
                ["the map has no lighting"] = value => mapComponent.LightingEnabled = value,
            };
            using (Assert.EnterMultipleScope())
            {
                foreach (var (what, set) in toggles)
                {
                    set(false);
                    Assert.That(IsHidden(), Is.False, $"Haze is hidden while {what}.");
                    set(true);
                }
            }

            Assert.That(IsHidden(), "Something was not put back.");
        });

        bool IsHidden() => Pair.Client.System<KsHazeSightSystem>().Get(eye, gridUid) != null;
    }

    /// <summary>
    ///     Two viewports in one frame, and two grids that are at the same place from their eyes.
    /// </summary>
    [Test]
    public async Task EyesAndGridsInOneFrameAreKeptApart()
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        var inside = await CreateEye(room, Vector2.Zero);
        var outside = await CreateEye(room, Outside, Vector2i.Up);
        var otherUid = EntityUid.Invalid;
        await Pair.Server.WaitPost(() =>
        {
            var otherGrid = Maps.CreateGridEntity(room.Comp4.MapID);
            Maps.SetTile(otherGrid, Middle, new Tile(1));
            Pair.Server.System<SharedTransformSystem>().SetWorldPosition(otherGrid, new Vector2(16f, 0f));
            otherUid = otherGrid.Owner;
        });
        await Pair.RunTicksSync(10);
        await Pair.Client.WaitAssertion(() =>
        {
            var system = Pair.Client.System<KsHazeSightSystem>();
            var gridUid = Pair.ToClientUid(room.Owner);
            var clientOtherUid = Pair.ToClientUid(otherUid);
            var atOther = new Eye { Position = outside.Position.Offset(new Vector2(16f, 0f)) };
            system.FrameUpdate(0f);
            var insideSight = system.Get(inside, gridUid)!;
            var outsideSight = system.Get(outside, gridUid)!;
            var otherSight = system.Get(atOther, clientOtherUid)!;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(otherSight.Position, Is.EqualTo(outsideSight.Position), "precondition: the other grid isn't at the same place from its eye");
                Assert.That(insideSight.Share(Middle), Is.EqualTo(1f), "From inside.");
                Assert.That(outsideSight.Share(Middle), Is.Zero, "From outside, after a look from inside.");
                Assert.That(otherSight.Share(Middle), Is.EqualTo(1f), "On another grid, without walls.");
                Assert.That(system.Get(inside, gridUid), Is.SameAs(insideSight), "Vapor and gases don't share a look.");
            }
        });
    }

    /// <summary>
    ///     Looks up what is on a tile, unlike in <see cref="KsHazeSightMeshTests"/>.
    /// </summary>
    [Test]
    public async Task LookingFromBehindAllocatesNothing()
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        var eye = await CreateEye(room, Outside, Vector2i.Up);
        await Pair.Client.WaitAssertion(() =>
        {
            var system = Pair.Client.System<KsHazeSightSystem>();
            var gridUid = Pair.ToClientUid(room.Owner);
            var shown = 0f;
            Run();
            Assert.That(shown, Is.Zero, "precondition: the room is in sight");
            Assert.That(Run(), Is.Zero);

            long Run()
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                // As if for the first time in a frame.
                system.FrameUpdate(0f);
                var sight = system.Get(eye, gridUid)!;
                foreach (var side in Directions)
                {
                    shown += sight.Share(Middle + side.ToIntVec() * 2);
                }

                return GC.GetAllocatedBytesForCurrentThread() - start;
            }
        });
    }
}
