#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Atmos;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Audio;

/// <summary>
///     Gas pumps run the continuous idle loop while moving nothing and the active loop while moving gas, and every
///         stopped, blocked, empty or leave-atmosphere path clears both the ambient flag and the continuous sounds.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPumpSoundsSystem))]
public sealed class KsPumpSoundsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string IdleFile = "/Audio/_KS14/Machines/FuelPump/fuel_pump_idle.ogg";
    private const string ActiveFile = "/Audio/_KS14/Machines/FuelPump/fuel_pump_active.ogg";
    private static readonly ProtoId<KsContinuousSoundPrototype> PumpIdle = "KsPumpIdle";
    private static readonly ProtoId<KsContinuousSoundPrototype> PumpActive = "KsPumpActive";
    private static readonly EntProtoId PressurePump = "GasPressurePump";
    private static readonly EntProtoId VolumePump = "GasVolumePump";

    private int SecondsToTicks(TimeSpan time) => (int)Math.Ceiling(time.TotalSeconds * SGameTiming.TickRate);

    private async Task WaitForPumpClips(EntityUid uid, string[] expected, string why)
    {
        // Let a stopped loop finish fading out; derive the bound from the prototype rather than its tuning.
        var timeoutTicks = SecondsToTicks(SProtoMan.Index(PumpActive).FadeOut * 2) + 30;
        List<string> clips = new();
        for (var elapsed = 0; elapsed < timeoutTicks; elapsed += 3)
        {
            await Pair.RunTicksSync(3);
            await Client.WaitPost(() => clips = ClientPumpClips(uid));
            if (clips.Count == expected.Length && clips.All(expected.Contains))
                return;
        }

        Assert.Fail($"{why}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", clips)}] after {timeoutTicks} ticks");
    }

    private static void FillNitrogen(GasMixture mixture, float pressure)
    {
        mixture.Clear();
        mixture.Temperature = Atmospherics.T20C;
        mixture.AdjustMoles(Gas.Nitrogen, pressure * mixture.Volume / (Atmospherics.R * Atmospherics.T20C));
    }

    private void Update(EntityUid uid)
    {
        var ev = new AtmosDeviceUpdateEvent(0.5f, null, null);
        SEntMan.EventBus.RaiseLocalEvent(uid, ref ev);
    }

    private void LeaveAtmosphere(EntityUid uid)
    {
        var ev = new AtmosDeviceDisabledEvent();
        SEntMan.EventBus.RaiseLocalEvent(uid, ref ev);
    }

    private void Check(EntityUid uid, bool idle, bool active, string why)
    {
        var sounds = SEntMan.System<KsSharedContinuousSoundSystem>();
        var ambient = SEntMan.GetComponent<AmbientSoundComponent>(uid);
        Assert.That(ambient.Enabled, Is.EqualTo(active), $"{why}: ambient flag");
        Assert.That(sounds.IsActive(uid, PumpIdle), Is.EqualTo(idle), $"{why}: idle loop");
        Assert.That(sounds.IsActive(uid, PumpActive), Is.EqualTo(active), $"{why}: active loop");
    }

    private async Task<(EntityUid Uid, PipeNode Inlet, PipeNode Outlet)> SpawnPumpAsync(EntProtoId prototype, MapCoordinates coordinates)
    {
        var nodeContainerSystem = Server.System<NodeContainerSystem>();
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(prototype, coordinates);
            SEntMan.System<PowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Pair.RunTicksSync(5);

        PipeNode? inlet = null;
        PipeNode? outlet = null;
        await Server.WaitAssertion(() =>
        {
            var inletName = "inlet";
            var outletName = "outlet";
            if (SEntMan.TryGetComponent<GasPressurePumpComponent>(uid, out var pressurePump))
            {
                inletName = pressurePump.InletName;
                outletName = pressurePump.OutletName;
            }
            else if (SEntMan.TryGetComponent<GasVolumePumpComponent>(uid, out var volumePump))
            {
                inletName = volumePump.InletName;
                outletName = volumePump.OutletName;
            }

            Assert.That(nodeContainerSystem.TryGetNodes(uid, inletName, outletName, out inlet, out outlet), "pump has nodes");

            // Only the test runs the pump: the game's own atmos update, landing between two steps of a test, would find
            //      the inlet already emptied and rightly go idle.
            SEntMan.System<AtmosDeviceSystem>().LeaveAtmosphere((uid, SEntMan.GetComponent<AtmosDeviceComponent>(uid)));
        });
        return (uid, inlet!, outlet!);
    }

    private List<string> ClientPumpClips(EntityUid serverUid)
    {
        var clips = new List<string>();
        var clientUid = ToClientUid(serverUid);
        var children = CEntMan.GetComponent<TransformComponent>(clientUid).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (CEntMan.TryGetComponent<AudioComponent>(childUid, out var audio)
                && !CEntMan.IsQueuedForDeletion(childUid))
                clips.Add(audio.FileName);
        }

        return clips;
    }

    [Test]
    public async Task PressurePumpClearsAmbientOnEmptyInletAndOnStopOrLeave()
    {
        var testMap = await Pair.CreateTestMap();
        var (uid, inlet, outlet) = await SpawnPumpAsync(PressurePump,
            new MapCoordinates(new System.Numerics.Vector2(0.5f, 0.5f), testMap.MapId));
        await Server.WaitAssertion(() =>
        {
            var pump = SEntMan.GetComponent<GasPressurePumpComponent>(uid);
            pump.Enabled = true;
            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            outlet.Air.Clear();
            outlet.Air.Temperature = Atmospherics.T20C;

            Update(uid);
            Check(uid, idle: false, active: true, "pressure pump moving gas");

            // #1: an empty inlet used to skip the ambience update and leave the last loop humming forever.
            inlet.Air.Clear();
            inlet.Air.Temperature = Atmospherics.T20C;
            Update(uid);
            Check(uid, idle: true, active: false, "pressure pump with an empty inlet");

            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            Update(uid);
            Check(uid, idle: false, active: true, "pressure pump moving gas again");

            pump.Enabled = false;
            Update(uid);
            Check(uid, idle: false, active: false, "pressure pump stopped");

            pump.Enabled = true;
            inlet.Air.Clear();
            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            outlet.Air.Clear();
            outlet.Air.Temperature = Atmospherics.T20C;
            Update(uid);
            Check(uid, idle: false, active: true, "setup: pressure pump active before leaving atmosphere");
            LeaveAtmosphere(uid);
            Assert.That(pump.Enabled, Is.False, "leaving the atmosphere disables the pump");
            Check(uid, idle: false, active: false, "pressure pump leaving atmosphere");
        });
    }

    [Test]
    public async Task VolumePumpClearsAmbientWhenBlockedOrEmptyAndStopsItsLoop()
    {
        var testMap = await Pair.CreateTestMap();
        var (uid, inlet, outlet) = await SpawnPumpAsync(VolumePump,
            new MapCoordinates(new System.Numerics.Vector2(0.5f, 0.5f), testMap.MapId));
        await Server.WaitAssertion(() =>
        {
            var pump = SEntMan.GetComponent<GasVolumePumpComponent>(uid);
            pump.Enabled = true;
            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            outlet.Air.Clear();
            outlet.Air.Temperature = Atmospherics.T20C;

            Update(uid);
            Check(uid, idle: false, active: true, "volume pump moving gas");
        });

        await WaitForPumpClips(uid, new[] { ActiveFile }, "client hears the active loop");

        await Server.WaitAssertion(() =>
        {
            var pump = SEntMan.GetComponent<GasVolumePumpComponent>(uid);

            // #1: a blocked pump returned before clearing ambience and the loop stayed on.
            inlet.Air.Clear();
            inlet.Air.Temperature = Atmospherics.T20C;
            Update(uid);
            Assert.That(pump.Blocked, "setup: the volume pump is blocked with an empty inlet");
            Check(uid, idle: true, active: false, "volume pump blocked");
        });

        await WaitForPumpClips(uid, new[] { IdleFile }, "client hears the idle loop after blocking");

        await Server.WaitAssertion(() =>
        {
            var pump = SEntMan.GetComponent<GasVolumePumpComponent>(uid);
            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            Update(uid);
            Check(uid, idle: false, active: true, "volume pump unblocked");

            pump.Enabled = false;
            Update(uid);
            Check(uid, idle: false, active: false, "volume pump stopped");

            pump.Enabled = true;
            FillNitrogen(inlet.Air, Atmospherics.OneAtmosphere);
            Update(uid);
            Check(uid, idle: false, active: true, "setup: volume pump active before leaving atmosphere");
            LeaveAtmosphere(uid);
            Assert.That(pump.Enabled, Is.False, "leaving the atmosphere disables the pump");
            Check(uid, idle: false, active: false, "volume pump leaving atmosphere");
        });

        await WaitForPumpClips(uid, Array.Empty<string>(), "the client stops the pump loop when the pump stops");
    }
}
