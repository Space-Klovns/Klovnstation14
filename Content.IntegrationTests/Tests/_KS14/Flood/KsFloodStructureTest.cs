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
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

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
        {
            var position = SComp<TransformComponent>(view).LocalPosition;
            Assert.That(maps.TileIndicesFor(map.Grid, map.Grid.Comp, SComp<TransformComponent>(view).Coordinates),
                Is.EqualTo(new Vector2i(1, 0)));
            Assert.That(position.X, Is.GreaterThan(second.Position.X), "it goes on to the edge of the last carpet");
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
