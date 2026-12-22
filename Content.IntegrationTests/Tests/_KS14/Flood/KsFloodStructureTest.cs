using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Shared.Actions;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Content.Shared.Doors;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.RCD.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodBiomassSystem))]
public sealed class KsFloodStructureTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Door = "KsFloodDoor";

    [Test]
    public async Task CameraCanMoveButCannotLeaveCarpet()
    {
        var map = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        var transform = SEntMan.System<SharedTransformSystem>();
        EntityUid view = default;
        EntityCoordinates second = default;
        await Server.WaitAssertion(() =>
        {
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var first = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(0, 0));
            second = maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(1, 0));
            SSpawnAtPosition("KsFloodCarpet", first);
            SSpawnAtPosition("KsFloodCarpet", second);
            view = SSpawnAtPosition("KsFloodView", first);
            var mover = SComp<Content.Shared.Movement.Components.InputMoverComponent>(view);
            Assert.That(mover.CanMove, Is.True);
            mover.HeldMoveButtons = Content.Shared.Movement.Systems.MoveButtons.Right;
        });
        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
            Assert.That(transform.InRange(SComp<TransformComponent>(view).Coordinates, second, 0.1f), Is.True));
    }

    [Test]
    public async Task BiomassIsRemovedWhenItsSupportingFloorDisappears()
    {
        var map = await Pair.CreateTestMap();
        var maps = SEntMan.System<SharedMapSystem>();
        EntityUid growth = default;
        EntityUid carpet = default;
        await Server.WaitAssertion(() =>
        {
            var tile = new Vector2i(1, 0);
            maps.SetTile(map.Grid, tile, map.Tile.Tile);
            var center = maps.GridTileToLocal(map.Grid, map.Grid.Comp, tile);
            carpet = SSpawnAtPosition("KsFloodCarpet", center);
            growth = SSpawnAtPosition(Growth, center);
            Assert.That(SEntMan.GetComponent<TransformComponent>(growth).Anchored, Is.True);
            maps.SetTile(map.Grid, tile, Tile.Empty);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(growth), Is.False);
            Assert.That(SEntMan.EntityExists(carpet), Is.False);
        });
    }

    [Test]
    public async Task NoLivingStructureCanBeDeconstructedByAnRcd()
    {
        await Server.WaitAssertion(() =>
        {
            var structures = 0;
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || !prototype.TryGetComponent<KsFloodBiomassComponent>(out _, SEntMan.ComponentFactory))
                    continue;

                structures++;
                Assert.That(prototype.TryGetComponent<RCDDeconstructableComponent>(out var rcd, SEntMan.ComponentFactory) &&
                            rcd.Deconstructable,
                    Is.False,
                    $"An RCD can remove {prototype.ID}");
            }

            Assert.That(structures, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task OnlyFloodCanOpenLivingDoors()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var door = SSpawnAtPosition(Door, center);
            var denied = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Human, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, denied);
            Assert.That(denied.Cancelled, Is.True);
            var allowed = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Combat, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, allowed);
            Assert.That(allowed.Cancelled, Is.False);
        });
    }
}
