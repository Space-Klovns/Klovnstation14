#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.CrewVehicle.Drive;
using Content.Shared._KS14.CrewVehicle.Horn;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Light.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Serilog.Events;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Saving the map a crew vehicle is on, parked or with someone at the wheel, and loading it again: what comes back is
///         a parked vehicle, whoever drove it having been left out of the save, that the next person to sit at its wheel
///         drives.
/// </summary>
[TestOf(typeof(VehicleSystem))]
public sealed class KsCrewVehicleSaveTest : KsCrewVehicleDriveTestBase
{
    [Test]
    public async Task ParkedHullIsDrivableAfterSaveAndLoad()
    {
        await SpawnHullAsync(Vector2.Zero);
        var saved = string.Empty;
        await Server.WaitAssertion(() => saved = Save());
        await LoadAndDriveAsync(saved);
    }

    [Test]
    public async Task HullSavedMidDriveIsParkedAndDrivableAfterLoad()
    {
        var scene = await SpawnHullAsync(Vector2.Zero);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);

        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Down);
        await RunTicks(TickRate / 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VehicleComponent>(scene.Hull).Operator, Is.EqualTo(SPlayer), "precondition: driven");
            Assert.That(SComp<PhysicsComponent>(scene.Hull).BodyType, Is.EqualTo(BodyType.KinematicController), "precondition: a controller");
            Assert.That(HullVelocity(scene.Hull).Length(), Is.GreaterThan(TopSpeed(scene.Hull) * 0.25f), "precondition: moving");
        });

        // Saved with the key still held: the driver is mid-drive.
        var saved = string.Empty;
        await Server.WaitAssertion(() => saved = Save(driverIsLeftOut: true));

        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Up);
        await StandAsync();
        await SettleAsync(scene.Hull);

        await LoadAndDriveAsync(saved, driverWasLeftOut: true);
    }

    /// <param name="driverIsLeftOut">
    ///     The driver isn't on the saved grid (they are on the interior's map), so the engine's serializer reports each
    ///         reference to them (the vehicle's operator, its relay, the actions it lent) as an error, and then reads them back
    ///         as nothing. That is how it treats any entity left out of a save, a rider on a lawnmower included, and it is
    ///         what this test saves on purpose: not an error of the vehicle's.
    /// </param>
    private string Save(bool driverIsLeftOut = false)
    {
        var writer = new StringWriter();
        var allowed = new List<string>();

        // Only what the engine says of a reference to the driver, by their uid, is let through: any other error of the
        //      serializer (a vehicle's own reference to something it lost) still fails the test.
        bool Judge(string sawmillName, LogEvent message)
        {
            if (!driverIsLeftOut || sawmillName != "entity_serializer" || message.Level != LogEventLevel.Error)
                return false;

            var rendered = message.RenderMessage();
            if (!rendered.Contains($"reference to a missing entity: {SPlayer} while serializing", StringComparison.Ordinal))
                return false;

            allowed.Add(rendered);
            return true;
        }

        Pair.ServerLogHandler.JudgeLog += Judge;
        try
        {
            Assert.That(SEntMan.System<MapLoaderSystem>().TrySaveGrid(MapData.Grid.Owner, writer), Is.True, "precondition: the grid saves");
        }
        finally
        {
            Pair.ServerLogHandler.JudgeLog -= Judge;
        }

        if (driverIsLeftOut)
            Assert.That(allowed, Is.Not.Empty, "the save of a mid-drive hull reports the driver left out: the test is judging what it says it is");

        return writer.ToString();
    }

    /// <summary>
    ///     Loads the saved grid into a map of its own, checks the hull on it is parked, then has the player drive it.
    /// </summary>
    private async Task LoadAndDriveAsync(string saved, bool driverWasLeftOut = false)
    {
        EntityUid hull = default;
        EntityUid loadedGrid = default;
        await Server.WaitPost(() =>
        {
            using var reader = new StringReader(saved);
            var options = DeserializationOptions.Default with { InitializeMaps = true, LogInvalidEntities = !driverWasLeftOut };
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadGrid(reader, "ks-save-test", out _, out var grid, options),
                Is.True, "the saved grid loads");
            loadedGrid = grid!.Value.Owner;

            // Not the original, which is still on the test floor.
            hull = SEntMan.AllEntities<KsCrewVehicleDriveComponent>()
                .Single(candidate => SEntMan.GetComponent<TransformComponent>(candidate).GridUid == loadedGrid).Owner;
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var vehicleComponent = SComp<VehicleComponent>(hull);
            Assert.That(vehicleComponent.Operator, Is.Null, "nobody drives the loaded hull, whoever drove the saved one");
            Assert.That(SEntMan.HasComponent<MovementRelayTargetComponent>(hull), Is.False, "nobody's keys are relayed to it");

            var prototypeBodyType = SEntMan.System<VehicleSystem>().KsGetParkedBodyType(hull);
            Assert.That(prototypeBodyType, Is.Not.Null);
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(prototypeBodyType), "it is parked, as its prototype parks it");

            var actionsSystem = SEntMan.System<SharedActionsSystem>();
            var horn = SComp<KsCrewVehicleHornComponent>(hull).ActionEntity!.Value;
            var headlight = SComp<UnpoweredFlashlightComponent>(hull).ToggleActionEntity!.Value;
            Assert.That(SComp<ActionComponent>(horn).AttachedEntity, Is.Null, "the horn action isn't held by anyone");
            Assert.That(SComp<ActionComponent>(headlight).AttachedEntity, Is.Null, "nor is the headlight's");
        });

        // And whoever sits at its wheel next drives it.
        HullScene scene = default!;
        await Server.WaitPost(() =>
        {
            var interiorSystem = SEntMan.System<KsCrewVehicleInteriorSystem>();
            Assert.That(interiorSystem.EnsureInterior((hull, SComp<KsCrewVehicleInteriorComponent>(hull)), out var interiorMap),
                Is.True, "the loaded hull loads its interior");
            var interiorGrid = SEntMan.AllEntities<MapGridComponent>()
                .Single(grid => SEntMan.GetComponent<TransformComponent>(grid).MapUid == interiorMap).Owner;
            var driverSeat = SEntMan.AllEntities<KsCrewVehicleDriverSeatComponent>()
                .First(seat => SEntMan.GetComponent<TransformComponent>(seat).MapUid == interiorMap).Owner;
            var passengerSeat = SEntMan.AllEntities<StrapComponent>()
                .First(seat => SEntMan.GetComponent<TransformComponent>(seat).MapUid == interiorMap &&
                               !SEntMan.HasComponent<KsCrewVehicleDriverSeatComponent>(seat)).Owner;
            scene = new HullScene(hull, interiorGrid, driverSeat, passengerSeat);
        });
        await RunTicks(5);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);

        var start = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VehicleComponent>(hull).Operator, Is.EqualTo(SPlayer), "the player drives the loaded hull");
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(BodyType.KinematicController));
            start = HullPosition(hull);
        });

        await HoldAsync(hull, DirectionFlag.North, TickRate);
        await Server.WaitAssertion(() =>
            Assert.That((HullPosition(hull) - start).Length(), Is.GreaterThan(TopSpeed(hull) * 0.25f), "and it drives"));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(ToClient(hull)).BodyType, Is.EqualTo(BodyType.KinematicController),
                "its client agrees on its body type"));

        await StandAsync();
        await SettleAsync(hull);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(SEntMan.System<VehicleSystem>().KsGetParkedBodyType(hull)),
                "parked again when its driver gets off"));
    }
}
