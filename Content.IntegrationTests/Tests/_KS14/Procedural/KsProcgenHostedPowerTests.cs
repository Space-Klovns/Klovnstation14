#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Procedural.Editor;
using Content.Server.Administration.Managers;
using Content.Server.Atmos.EntitySystems;
using Content.Server._KS14.Procedural;
using Content.Server._KS14.Procedural.Editor;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Atmos;
using Content.Shared.CCVar;
using Content.Shared.Doors.Components;
using Content.Shared.Light.Components;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Server.Console;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Input;
using HostedEditor = Content.Server._KS14.Procedural.Editor.KsProcgenHostedEditorEui;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

public sealed class KsProcgenHostedPowerTests : KsProcgenGameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, ServerLightTree = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksProcgenAssembly
  id: KsProcgenHostedPowerComputerFixture
  anchorMember: Device
  members:
  - id: Device
    entity: ComputerAlert
    role: Equipment
    requiresInteractionApproach: true

- type: ksProcgenEntityPack
  id: KsProcgenHostedPowerPackFixture
  assemblies:
  - id: Console
    assembly: KsProcgenHostedPowerComputerFixture
    minimumCount: 1

- type: ksProcgenLightingPack
  id: KsProcgenHostedPowerLightsFixture
  fixtures:
  - id: WiredLight
    entity: PoweredLEDLightPostSmall
    preferredSpacing: 6
    supply: CallerSupplied

- type: ksProcgenRoomTheme
  id: KsProcgenHostedPowerThemeFixture
  tilePacks:
  - pack: KsProcgenOfficeTiles
  wallPacks:
  - pack: KsProcgenOfficeWalls
  entityPacks:
  - pack: KsProcgenHostedPowerPackFixture
  lightingPacks:
  - pack: KsProcgenHostedPowerLightsFixture
  goals:
    furnishingDensity: 0
    lightingCoverage: 0.45

- type: ksProcgenElectricalProfile
  id: KsProcgenHostedOperatingPowerFixture
  mode: AutoDistribute
  supplyRequirement: WiredOnly
  initialChargeFraction: 0.1

- type: ksProcgenAtmosphereProfile
  id: KsProcgenHostedStableAirFixture
  mode: Fill
  pressureKPa: 101.325
  temperatureKelvin: 293.15
  stateRequirement: StableAtRest
  observationTicks: 45
  moleFractions:
    Oxygen: 0.21
    Nitrogen: 0.79

- type: ksProcgenAreaProfile
  id: KsProcgenHostedPowerTestArea
  atmosphereProfile: KsProcgenHostedStableAirFixture
  theme: KsProcgenHostedPowerThemeFixture
  electricalProfile: KsProcgenHostedOperatingPowerFixture
  roomSubdivision:
    minimumRoomCells: 12
    preferredMaximumRoomCells: 32

- type: ksProcgenRoomTheme
  id: KsProcgenHostedGasTestTheme
  parent: KsProcgenEmptyOfficeThemeFixture
  electricalProfile: KsProcgenAutomaticElectrical

- type: ksProcgenAreaProfile
  id: KsProcgenHostedGasTestArea
  atmosphereProfile: KsProcgenHostedStableAirFixture
  theme: KsProcgenHostedGasTestTheme
  electricalProfile: KsProcgenDisabledElectrical
  roomSubdivision:
    minimumRoomCells: 12
    preferredMaximumRoomCells: 32";

    [TestCase("power")]
    [TestCase("gas")]
    [TestCase("drift")]
    [TestCase("timeout")]
    public async Task HostedPowerTrialRunsFromConnectedMapperWindow(string mode)
    {
        var powered = mode == "power";
        float? previousAtmosTickRate = null;
        const int seed = 23;
        const string hostKey = "HostedPowerFixture";
        EntityUid originalMap = default;
        EntityUid[] beforeTrial = [];
        HostedEditor? editor = null;
        string sourceId = string.Empty;
        string hostCheckCommand = string.Empty;
        try
        {
            // Exercise the real lamp power-up sound after the native startup cooldown.
            await Pair.RunTicksSync(135);
            await AssertOnServer(() =>
            {
                var maps = Server.System<SharedMapSystem>();
                if (mode == "timeout")
                {
                    var configuration = Server.ResolveDependency<IConfigurationManager>();
                    previousAtmosTickRate = configuration.GetCVar(CCVars.AtmosTickRate);
                    configuration.SetCVar(CCVars.AtmosTickRate, 0.1f);
                }
                Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!);
                var areas = Server.System<KsProcgenAreaSnapshotSystem>();
                var transforms = Server.System<SharedTransformSystem>();
                var tiles = Server.ResolveDependency<ITileDefinitionManager>();
                var floor = new Tile(tiles["FloorSteel"].TileId);
                originalMap = maps.CreateMap(out var mapId, runMapInit: false);
                maps.SetPaused(mapId, true);
                var grid = maps.CreateGridEntity(mapId);
                grid.Comp.CanSplit = false;
                for (var x = -1; x <= 8; x++)
                for (var y = -1; y <= 6; y++)
                {
                    if (x is not (-1 or 8) && y is not (-1 or 6))
                        continue;
                    maps.SetTile(grid, new Vector2i(x, y), floor);
                    if (x != -1 || y != 0)
                        SEntMan.SpawnEntity("WallSolid", At(x, y));
                }

                maps.SetTile(grid, new Vector2i(-2, 0), floor);
                maps.SetTile(grid, new Vector2i(-2, 1), floor);
                SEntMan.SpawnEntity("Airlock", At(-1, 0));
                if (powered)
                {
                    var source = SEntMan.SpawnEntity("DebugGenerator", At(-2, 1));
                    sourceId = SEntMan.GetNetEntity(source).ToString();
                    SEntMan.SpawnEntity("CableHV", At(-2, 1));
                    SEntMan.SpawnEntity("CableHV", At(-2, 0));
                    SEntMan.SpawnEntity("CableHV", At(-1, 0));
                    SEntMan.SpawnEntity("CableApcExtension", At(-1, 0));
                    maps.SetTile(grid, new Vector2i(0, 0), floor);
                    SEntMan.SpawnEntity("CableApcExtension", At(0, 0));
                }
                for (var x = 0; x < 8; x++)
                for (var y = 0; y < 6; y++)
                {
                    var marker = SEntMan.SpawnEntity("KsProcgenAreaCell", At(x, y));
                    transforms.SetCoordinates(marker, At(x, y));
                    SEntMan.GetComponent<KsProcgenAreaCellComponent>(marker).Profile =
                        powered ? "KsProcgenHostedPowerTestArea" : "KsProcgenHostedGasTestArea";
                }
                var port = SEntMan.SpawnEntity("KsProcgenEntrance", At(-1, 0));
                Assert.That(areas.BindMarkerToGrid(grid.Owner, port, new(-1, 0)), Is.Null);
                SEntMan.GetComponent<KsProcgenEntranceComponent>(port).InwardNormal = new(1, 0);

                maps.InitializeMap(mapId, unpause: false);
                beforeTrial = SEntMan.GetEntities().ToArray();
                editor = new HostedEditor(grid.Owner, hostKey);
                Server.ResolveDependency<Content.Server.EUI.EuiManager>().OpenEui(editor, ServerSession!);

                var area = ((KsProcgenHostedEditorState) editor.GetNewState()).Areas.Single();
                hostCheckCommand = $"ksprocgen_host_check {SEntMan.GetNetEntity(grid.Owner)} {hostKey} {area.Id} {seed} " +
                    (powered ? $"operate {sourceId}" : "observe-gas");
                Server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(ServerSession, hostCheckCommand);
                Assert.That(Server.System<KsProcgenHostedJobSystem>().Cancel(ServerSession), Is.True,
                    "The real console command must admit the same trial and queue it before cancellation.");

                EntityCoordinates At(int x, int y) => new(grid.Owner, new Vector2(x + 0.5f, y + 0.5f));
            });
            await Pair.RunTicksSync(10);
            KsProcgenHostedEditorPanel panel = null!;
            Button operate = null!;
            GUIBoundKeyEventArgs pressed = null!;
            GUIBoundKeyEventArgs released = null!;
            await Client.WaitPost(() =>
            {
                var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
                panel = windows.Children.OfType<KsProcgenHostedEditorWindow>().Single().Panel;
                panel.FindControl<LineEdit>("SeedInput").Text = seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
                panel.FindControl<LineEdit>("PowerSourceInput").Text = sourceId;
                operate = panel.FindControl<Button>(powered ? "OperateButton" : "ObserveGasButton");
                var coordinates = new ScreenCoordinates(operate.GlobalPixelPosition + operate.PixelSize / 2,
                    operate.Window?.Id ?? default);
                var relative = coordinates.Position / operate.UIScale - operate.GlobalPosition;
                var relativePixel = coordinates.Position - operate.GlobalPixelPosition;
                pressed = new(EngineKeyFunctions.UIClick, BoundKeyState.Down, coordinates, default, relative, relativePixel);
                released = new(EngineKeyFunctions.UIClick, BoundKeyState.Up, coordinates, default, relative, relativePixel);
            });
            await Client.DoGuiEvent(operate, pressed);
            await Client.DoGuiEvent(operate, released);
            await Pair.RunTicksSync(10);
            await AssertOnServer(() =>
            {
                var state = (KsProcgenHostedEditorState) editor!.GetNewState();
                Assert.That(state.Phase, Is.EqualTo(KsProcgenHostedEditorPhase.Operating), state.Issue);
                Assert.That(Server.System<KsProcgenHostedJobSystem>().Cancel(ServerSession, new object()), Is.False);
            });

            if (!powered)
            {
                if (mode == "drift")
                {
                    await AssertOnServer(() =>
                    {
                        var grid = SEntMan.GetEntities().Except(beforeTrial).Single(uid => SEntMan.HasComponent<MapGridComponent>(uid));
                        var atmos = Server.System<AtmosphereSystem>();
                        var mixture = atmos.GetTileMixture(grid, null, new(1, 1), excite: true)!;
                        Assert.That(mixture.Pressure, Is.GreaterThan(50f));
                        mixture.AdjustMoles(Gas.Nitrogen, 250f);
                    });
                }

                await Pair.RunTicksSync(mode == "timeout" ? 300 : 70);
                var gasFingerprint = string.Empty;
                var gasIssue = mode switch
                {
                    "drift" => "HostedGasStableMixtureDrift",
                    "timeout" => "HostedGasObservationTimeout",
                    _ => null,
                };
                await AssertOnServer(() =>
                {
                    var state = (KsProcgenHostedEditorState) editor!.GetNewState();
                    Assert.That(state.Phase, Is.EqualTo(KsProcgenHostedEditorPhase.Operated), state.Issue);
                    Assert.That(state.PowerReport, Is.Null);
                    Assert.That(state.GasReport, Is.Not.Null);
                    var gas = state.GasReport!;
                    Assert.That(gas.Issue, Is.EqualTo(gasIssue), gas.ToString());
                    if (mode == "gas")
                    {
                        Assert.That(gas.ObservedTicks, Is.GreaterThanOrEqualTo(45));
                        Assert.That(gas.Cycles, Is.GreaterThan(1));
                        Assert.That(gas.Domains, Is.Not.Empty);
                        Assert.That(gas.Domains!.All(domain => domain.TotalMoles > 0 && domain.PeakPressureErrorKPa <= 0.1), Is.True);
                    }
                    else if (mode == "drift")
                    {
                        Assert.That(gas.ObservedTicks, Is.LessThan(45));
                        Assert.That(gas.Domains, Is.Not.Empty);
                        Assert.That(gas.Domains!.Max(domain => domain.PeakPressureErrorKPa), Is.GreaterThan(0.1));
                    }
                    else
                    {
                        Assert.That(gas.ObservedTicks, Is.GreaterThanOrEqualTo(285));
                        Assert.That(gas.Cycles, Is.Zero);
                        Assert.That(gas.Domains, Is.Empty);
                    }
                    Assert.That(gas.Fingerprint, Is.Not.Null.And.Not.EqualTo(state.Report!.Fingerprint));
                    gasFingerprint = gas.Fingerprint!;
                    Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(beforeTrial));
                });
                await Client.WaitPost(() =>
                {
                    Assert.That(panel.FindControl<LineEdit>("Fingerprint").Text, Is.EqualTo(gasFingerprint));
                    Assert.That(panel.FindControl<RichTextLabel>("Progress").GetMessage(), Does.Contain(gasIssue ?? "Stable at rest"));
                    if (mode != "timeout")
                        Assert.That(panel.FindControl<RichTextLabel>("Progress").GetMessage(), Does.Contain("peak per-tile deviations"));
                });
                if (mode == "gas")
                {
                    var clientConsole = Client.ResolveDependency<IClientConsoleHost>();
                    var consoleOutput = new List<string>();
                    void CaptureLine(object? _, AddStringArgs message) => consoleOutput.Add(message.Text.ToString());

                    await Client.WaitPost(() => clientConsole.AddString += CaptureLine);
                    try
                    {
                        await AssertOnServer(() =>
                            Server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(ServerSession, hostCheckCommand));
                        await Pair.RunTicksSync(80);
                        await Client.WaitPost(() =>
                        {
                            Assert.That(consoleOutput.Any(line => line.Contains("Stable at rest", StringComparison.Ordinal)), Is.True);
                            Assert.That(consoleOutput.Any(line => line.Contains("peak per-tile deviations", StringComparison.Ordinal)), Is.True);
                        });
                        await AssertOnServer(() => Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(beforeTrial)));
                    }
                    finally
                    {
                        await Client.WaitPost(() => clientConsole.AddString -= CaptureLine);
                    }
                }
                return;
            }

            await Pair.RunTicksSync(35);
            await AssertOnServer(() =>
            {
                Assert.That(SEntMan.GetEntities().Except(beforeTrial).Any(uid =>
                    SEntMan.HasComponent<AudioComponent>(uid) &&
                    SEntMan.TryGetComponent(uid, out TransformComponent? transform) &&
                    SEntMan.HasComponent<PoweredLightComponent>(transform.ParentUid)), Is.True,
                    "The native power-up sound must exist on the disposable grid during the trial.");
            });
            var doorSounds = new HashSet<(int X, int Y, string Sound)>();
            var terminal = false;
            for (var batch = 0; batch < 120 && !terminal; batch++)
            {
                await Pair.RunTicksSync(5);
                await AssertOnServer(() =>
                {
                    var state = (KsProcgenHostedEditorState) editor!.GetNewState();
                    terminal = state.Phase != KsProcgenHostedEditorPhase.Operating;
                    foreach (var uid in SEntMan.GetEntities().Except(beforeTrial))
                    {
                        if (!SEntMan.TryGetComponent(uid, out AudioComponent? audio) ||
                            audio.FileName is not ("/Audio/Machines/airlock_open.ogg" or "/Audio/Machines/airlock_close.ogg") ||
                            !SEntMan.TryGetComponent(uid, out TransformComponent? soundPose) ||
                            !SEntMan.HasComponent<DoorComponent>(soundPose.ParentUid))
                            continue;
                        var position = SEntMan.GetComponent<TransformComponent>(soundPose.ParentUid).LocalPosition;
                        doorSounds.Add(((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y), audio.FileName));
                    }
                });
            }
            var fingerprint = string.Empty;
            string[] roomIds = [];
            await AssertOnServer(() =>
            {
                var state = (KsProcgenHostedEditorState) editor!.GetNewState();
                Assert.That(state.Phase, Is.EqualTo(KsProcgenHostedEditorPhase.Operated), state.Issue);
                var power = state.PowerReport!;
                Assert.That(power.Samples, Is.EqualTo(60));
                Assert.That(power.Loads, Is.Positive);
                Assert.That(power.LoadsMet, Is.EqualTo(power.Loads));
                Assert.That(power.Gas, Is.Not.Null, state.Report?.GasIssue);
                var gas = power.Gas!;
                Assert.That(gas.Issue, Is.Null, gas.ToString());
                Assert.That(gas.RequiredTicks, Is.EqualTo(45));
                Assert.That(gas.ObservedTicks, Is.GreaterThanOrEqualTo(gas.RequiredTicks));
                Assert.That(gas.Cycles, Is.GreaterThan(1));
                Assert.That(power.Doors, Is.Not.Null);
                var doors = power.Doors!;
                var entrance = doors.Single(door => door.X == -1 && door.Y == 0);
                Assert.That(entrance.Issue, Is.Null, entrance.ToString());
                Assert.That(entrance.Ticks, Is.Positive);
                Assert.That(entrance.PortId, Is.Not.Null.And.Not.Empty);
                Assert.That(doors.Any(door => door.PortId == null), Is.True,
                    "The stage must contain a generated airlock as well as the preserved entrance.");
                foreach (var door in doors)
                {
                    Assert.That(door.Issue, Is.Null, door.ToString());
                    Assert.That(doorSounds.Contains((door.X, door.Y, "/Audio/Machines/airlock_open.ogg")), Is.True, door.ToString());
                    Assert.That(doorSounds.Contains((door.X, door.Y, "/Audio/Machines/airlock_close.ogg")), Is.True, door.ToString());
                }
                Assert.That(power.SourceBackedLoads, Is.EqualTo(power.Loads));
                var light = power.Lighting!;
                Assert.That(light.Samples, Is.EqualTo(power.Samples), light.ToString());
                Assert.That(light.SamplesMeetingTargets, Is.EqualTo(light.Samples), light.ToString());
                Assert.That(light.PoweredFixtures, Is.Positive);
                Assert.That(light.EmittingPoweredFixtures, Is.EqualTo(light.PoweredFixtures));
                Assert.That(light.Issue, Is.Null, light.ToString());
                Assert.That(light.LitCells, Is.Positive, light.ToString());
                Assert.That(light.RoomsMeetingTarget, Is.EqualTo(light.Rooms));
                Assert.That(light.RoomCoverage, Has.Length.EqualTo(light.Rooms));
                Assert.That(light.RoomCoverage.Sum(room => room.FloorCells), Is.EqualTo(light.SampledCells));
                Assert.That(light.RoomCoverage.Sum(room => room.LitCells), Is.EqualTo(light.LitCells));
                Assert.That(light.RoomCoverage.All(room => room.MeetsTarget && room.RequiredLitCells > 0), Is.True);
                roomIds = light.RoomCoverage.Select(room => room.RoomId).ToArray();
                Assert.That(roomIds, Is.Unique);
                fingerprint = power.Fingerprint;
                Assert.That(fingerprint, Is.Not.EqualTo(state.Report!.Fingerprint));
                Assert.That(SEntMan.GetEntities(), Is.EquivalentTo(beforeTrial));
            });
            await Client.WaitPost(() =>
            {
                Assert.That(panel.FindControl<LineEdit>("Fingerprint").Text, Is.EqualTo(fingerprint));
                var report = panel.FindControl<RichTextLabel>("Progress").GetMessage();
                Assert.That(report, Does.Contain("Opened, crossed and resealed"));
                Assert.That(report, Does.Contain("Generated door"));
                Assert.That(report, Does.Contain("Stable at rest"));
                foreach (var roomId in roomIds)
                    Assert.That(report, Does.Contain(roomId));
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (editor is { IsShutDown: false })
                    editor.Close();
                if (previousAtmosTickRate is { } tickRate)
                    Server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.AtmosTickRate, tickRate);
                if (SEntMan.EntityExists(originalMap))
                    SEntMan.DeleteEntity(originalMap);
            });
            await Pair.RunTicksSync(5);
        }
    }
}
