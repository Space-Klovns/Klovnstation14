#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.DeviceLinking.Systems;
using Content.Shared._KS14.Bulkheads;
using Content.Shared.DeviceLinking;
using Content.Shared.Doors.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Bulkheads;

[TestFixture]
public sealed class KsBulkheadTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Bulkhead = "KsBulkhead";
    private static readonly EntProtoId Console = "KsBulkheadControlComputer";
    private static readonly ProtoId<SourcePortPrototype> PressedPort = "Pressed";
    private static readonly ProtoId<SinkPortPrototype> TogglePort = "Toggle";

    [Test]
    public async Task OneDeviceLinkAndOneMapMarkerControlTheSameCardinalGroup()
    {
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var map = SEntMan.System<SharedMapSystem>();
        var ui = SEntMan.System<SharedUserInterfaceSystem>();
        var links = SEntMan.System<DeviceLinkSystem>();
        EntityUid first = default, middle = default, last = default, diagonal = default, console = default;

        await Server.WaitAssertion(() =>
        {
            for (var x = 0; x < 5; x++)
            {
                for (var y = 0; y < 3; y++)
                    map.SetTile(grid, new Vector2i(x, y), testMap.Tile.Tile);
            }

            first = SEntMan.SpawnAttachedTo(Bulkhead, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(0, 0)));
            middle = SEntMan.SpawnAttachedTo(Bulkhead, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(1, 0)));
            last = SEntMan.SpawnAttachedTo(Bulkhead, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(1, 1)));
            diagonal = SEntMan.SpawnAttachedTo(Bulkhead, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(2, 2)));
            console = SEntMan.SpawnAttachedTo(Console, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(4, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);

            var source = SEntMan.SpawnAttachedTo(null, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(0, 1)));
            links.EnsureSourcePorts(source, PressedPort);
            Assert.That(links.ToggleLink(null, source, first, PressedPort, TogglePort), Is.True);
            links.InvokePort(source, PressedPort);

            Assert.That(State(first), Is.EqualTo(DoorState.Opening));
            Assert.That(State(middle), Is.EqualTo(DoorState.Opening));
            Assert.That(State(last), Is.EqualTo(DoorState.Opening));
            Assert.That(State(diagonal), Is.EqualTo(DoorState.Closed));
        });

        var opened = false;
        for (var batch = 0; batch < 20 && !opened; batch++)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() => opened = State(first) == DoorState.Open && State(middle) == DoorState.Open
                && State(last) == DoorState.Open);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(opened, Is.True, "The linked group should have finished opening.");
            var openedUi = new BoundUIOpenedEvent(KsBulkheadUiKey.Key, console, console);
            SEntMan.EventBus.RaiseLocalEvent(console, openedUi);
            Assert.That(ui.TryGetUiState<KsBulkheadUiState>(console, KsBulkheadUiKey.Key, out var state), Is.True);
            Assert.That(state!.Groups.Select(group => group.Markers.Count), Is.EquivalentTo(new[] { 3, 1 }));

            var toggle = new KsBulkheadToggleMessage(SEntMan.GetNetEntity(last)) { UiKey = KsBulkheadUiKey.Key };
            SEntMan.EventBus.RaiseLocalEvent(console, toggle);

            Assert.That(State(first), Is.EqualTo(DoorState.Closing));
            Assert.That(State(middle), Is.EqualTo(DoorState.Closing));
            Assert.That(State(last), Is.EqualTo(DoorState.Closing));
            Assert.That(State(diagonal), Is.EqualTo(DoorState.Closed));
        });
    }

    private DoorState State(EntityUid uid) => SEntMan.GetComponent<DoorComponent>(uid).State;
}
