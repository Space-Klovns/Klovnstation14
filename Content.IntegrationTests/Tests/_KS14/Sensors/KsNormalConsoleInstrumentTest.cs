#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Shuttles.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Sensors;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Wires;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     The normal shuttle console opens the instrument window and goes on seeing every grid: maps place it and no sensors, so a
///         sensor picture on it would be an empty scope. The KS consoles keep their fog of war.
/// </summary>
[TestOf(typeof(KsInstrumentWindow))]
public sealed class KsNormalConsoleInstrumentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId NormalConsole = "ComputerShuttle";
    private static readonly EntProtoId SensorConsole = "KsComputerShuttle";
    private static readonly EntProtoId Human = "MobHuman";

    private EntityUid _consoleUid;

    private KsInstrumentWindow[] OpenWindows()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsInstrumentWindow>().ToArray();
    }

    private async Task<KsInstrumentWindow> Open(EntProtoId console)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _consoleUid = SEntMan.SpawnEntity(console, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            var userUid = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(_consoleUid, ShuttleConsoleUiKey.Key, userUid);
        });
        await Pair.RunTicksSync(15);

        KsInstrumentWindow window = null!;
        await Client.WaitPost(() => window = OpenWindows().Single());
        return window;
    }

    [Test]
    public async Task OnlyTheNormalConsoleOpensTheInstrumentWindowWithAnOpenPicture()
    {
        var window = await Open(NormalConsole);

        await Client.WaitAssertion(() =>
        {
            Assert.That(window.KsOpenPicture, Is.True, "The normal console has no sensors, so its picture has to be open.");
            Assert.That(window.KsEsmTabShown, Is.False, "Without sensors the ESM tab has nothing on it.");
            Assert.That(window.KsMapOpenPicture, Is.True, "The chart has to list the grids too.");
            Assert.That(window.KsRadarOpenPicture, Is.True, "The scope has to draw them.");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(
                SProtoMan.Index(NormalConsole).TryGetComponent<KsSensorConsoleComponent>(out _, SEntMan.ComponentFactory),
                Is.False,
                "No map places sensors, so a sensor console here is an empty scope on every shuttle.");

            // The partial replaces the mapping's shuttle key, and upstream's other interface has to have survived it.
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().HasUi(_consoleUid, WiresUiKey.Key), Is.True, "The partial lost upstream's wires interface.");
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(_consoleUid));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(OpenWindows(), Is.Empty, "precondition: the normal console's window is gone"));

        var sensorWindow = await Open(SensorConsole);
        await Client.WaitAssertion(() =>
        {
            Assert.That(sensorWindow.KsOpenPicture, Is.False, "A sensor console keeps its fog of war.");
            Assert.That(sensorWindow.KsEsmTabShown, Is.True, "A sensor console has something for its ESM tab.");
            Assert.That(sensorWindow.KsMapOpenPicture, Is.False, "A sensor console's chart keeps its fog of war.");
            Assert.That(sensorWindow.KsRadarOpenPicture, Is.False, "A sensor console's scope keeps its fog of war.");
        });
    }

    [Test]
    public void AnOpenPictureDrawsWhatUpstreamWouldAndAFogOfWarWhatItTracks()
    {
        Assert.That(KsRadarControl.KsIsForeignGridShown(openPicture: true, upstreamWouldDraw: true, liveContact: false), Is.True);
        Assert.That(KsRadarControl.KsIsForeignGridShown(openPicture: true, upstreamWouldDraw: false, liveContact: true), Is.False, "IFF hiding still counts.");
        Assert.That(KsRadarControl.KsIsForeignGridShown(openPicture: false, upstreamWouldDraw: true, liveContact: false), Is.False);
        Assert.That(KsRadarControl.KsIsForeignGridShown(openPicture: false, upstreamWouldDraw: false, liveContact: true), Is.True);
    }

    [Test]
    public async Task AnIffLabelGivesTheDistanceToATurnedGridAwayFromTheOrigin()
    {
        var testMap = await Pair.CreateTestMap();
        var gridUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var grid = SEntMan.System<SharedMapSystem>().CreateGridEntity(testMap.MapId);
            gridUid = grid.Owner;
            SEntMan.System<SharedMapSystem>().SetTile(grid, Vector2i.Zero, testMap.Tile.Tile);
            // The middle of its one tile is half a tile from its own origin, along both axes.
            SEntMan.System<SharedTransformSystem>().SetWorldPositionRotation(gridUid, new Vector2(30.5f, 39.5f), Angle.FromDegrees(90));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            var clientGridUid = CEntMan.GetEntity(SEntMan.GetNetEntity(gridUid));
            var labels = new KsIffLabels(null!, CEntMan.System<SharedShuttleSystem>(), transformSystem);

            var distance = labels.DistanceTo((clientGridUid, CEntMan.GetComponent<PhysicsComponent>(clientGridUid)), new Vector2(27f, 36f));
            Assert.That(distance, Is.EqualTo(5f).Within(0.01f), "The tile's middle is at (30, 40).");
        });
    }
}
