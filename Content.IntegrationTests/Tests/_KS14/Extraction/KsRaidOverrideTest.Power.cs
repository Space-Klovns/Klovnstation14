#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Power;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Power;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The crew and the plant's power: the Redacted switch the plant's switches back on whoever turned them off, and sabotage
///         (a cut cable, an unanchored machine) stays a block until a contractor mends it.
/// </summary>
public sealed partial class KsRaidOverrideTest
{
    private readonly EntProtoId _plantCable = "CableApcExtension";

    public enum Sabotage
    {
        CutCable,
        UnanchoredInjector,
        UnanchoredGenerator,
    }

    private bool IsPowered(EntityUid mapUid) => Server.System<KsRaidPowerSystem>().IsPowered(mapUid);

    private bool SwitchedOn(EntityUid uid) => SComp<KsPowerSwitchComponent>(uid).On;

    private async Task SetSwitch(EntityUid uid, bool on)
    {
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(uid, on));
        await Pair.RunTicksSync(SettleTicks);
    }

    private EntityCoordinates InjectorTile(EntityUid mapUid) => SComp<TransformComponent>(SComp<KsRaidPowerComponent>(mapUid).Injector!.Value).Coordinates;

    /// <summary>
    ///     Does what a contractor (or the code's own path) does to the plant to keep it down; returns what mends it.
    /// </summary>
    private async Task<Func<Task>> Break(EntityUid mapUid, Sabotage sabotage)
    {
        var power = SComp<KsRaidPowerComponent>(mapUid);
        var transformSystem = Server.System<SharedTransformSystem>();
        var coordinates = InjectorTile(mapUid);
        EntityUid? machineUid = sabotage switch
        {
            Sabotage.UnanchoredInjector => power.Injector,
            Sabotage.UnanchoredGenerator => power.Generator,
            _ => null,
        };

        await Server.WaitPost(() =>
        {
            if (machineUid is { } machine)
            {
                transformSystem.Unanchor(machine);
                return;
            }

            var grid = SComp<KsRaidMapComponent>(mapUid).GridUid;
            var anchored = Server.System<SharedMapSystem>().GetAnchoredEntitiesEnumerator(grid, SComp<MapGridComponent>(grid), Server.System<SharedMapSystem>().TileIndicesFor(grid, SComp<MapGridComponent>(grid), coordinates));
            var cables = new List<EntityUid>();
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (SEntMan.HasComponent<CableComponent>(anchoredUid))
                    cables.Add(anchoredUid.Value);
            }

            Assert.That(cables, Is.Not.Empty, "precondition: the injector's tile has the plant's cable");
            foreach (var cableUid in cables)
            {
                SEntMan.DeleteEntity(cableUid);
            }
        });

        await Pair.RunTicksSync(SettleTicks);
        Assert.That(IsPowered(mapUid), Is.False, $"precondition: {sabotage} should put the plant down");

        return async () =>
        {
            await Server.WaitPost(() =>
            {
                if (machineUid is { } machine)
                    transformSystem.AnchorEntity(machine);
                else
                    SEntMan.SpawnEntity(_plantCable, coordinates);
            });

            await Pair.RunTicksSync(SettleTicks);
        };
    }

    [Test]
    public async Task TheCrewSwitchTheGeneratorOrTheInjectorBackOnWhoeverSwitchedItOff([Values] bool injector)
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var power = SComp<KsRaidPowerComponent>(mapUid);
        var off = injector ? power.Injector!.Value : power.Generator!.Value;
        await SetSwitch(off, false);
        Assert.That(IsPowered(mapUid), Is.False, "precondition: the switch puts the plant down, with no response cut");
        Assert.That(SComp<KsRaidResponseStateComponent>(mapUid).PowerCut, Is.Not.EqualTo(KsRaidResponsePowerCut.Cut), "precondition: not the response's own cut");

        await Arrive(ruleUid, mapUid, 2, atConsole: true);
        await WaitFor(() => IsPowered(mapUid) && Stage(mapUid) == KsRaidOverrideStage.WindingUp, SlackSeconds, "the crew should bring the power back and start winding up");
        Assert.That(SwitchedOn(power.Generator!.Value) && SwitchedOn(power.Injector!.Value), Is.True, "both switches are on");
        Assert.That(await Heard(), Is.EqualTo(new[] { PowerRestoredMessage, RequestMessage }), "the restore is announced once, then the request");
    }

    [Test]
    public async Task SabotageKeepsThePlantDownAndTheOverrideOffUntilItIsMended([Values] Sabotage sabotage)
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var power = SComp<KsRaidPowerComponent>(mapUid);
        var probe = Server.System<KsRaidPowerProbeSystem>();
        var mend = await Break(mapUid, sabotage);
        await SetSwitch(power.Injector!.Value, false);

        await Arrive(ruleUid, mapUid, 2, atConsole: true);
        await Pair.RunTicksSync(SettleTicks);
        Assert.That(SwitchedOn(power.Injector!.Value) && SwitchedOn(power.Generator!.Value), Is.True, "the switches are undone");
        Assert.That(IsPowered(mapUid), Is.False, "sabotage is not");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Idle), "the override does not start");
        Assert.That(await Heard(), Is.Empty, "and nothing is announced as restored");

        // Past the window in which a remote switch's change would count as the switch's (the theme's, set on the plant).
        await RunSeconds(Seconds(power.RemoteSwitchWindow) + SlackSeconds);
        await Server.WaitPost(() => probe.Records.Clear());
        await mend();
        Assert.That(IsPowered(mapUid), Is.True, "mending it brings the plant up");
        Assert.That(probe.Records.Select(record => (record.Powered, record.Cause)), Is.EqualTo(new[] { (true, KsRaidPowerChangeCause.Plant) }), "as a plant change, not a remote one");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "and the crew start the override");
        Assert.That(await Heard(), Is.EqualTo(new[] { RequestMessage }), "the crew did not restore it, so say nothing of it");
    }

    [Test]
    public async Task ASwitchFlippedOffAgainIsPutBackAfterTheDelayAndTheOverrideStartsOver()
    {
        var (ruleUid, mapUid, _, _) = await StartOverride(running: false);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var power = SComp<KsRaidPowerComponent>(mapUid);

        var flipped = Now;
        await SetSwitch(power.Injector!.Value, false);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Aborted), "precondition: the power going down stops the wind-up");

        await RunSeconds(Seconds(config.RestoreDelay) / 2f);
        Assert.That(IsPowered(mapUid), Is.False, "the crew take their time");

        await WaitFor(() => IsPowered(mapUid), Seconds(config.RestoreDelay) + SlackSeconds, "the crew should switch it back on");
        Assert.That(Now - flipped, Is.GreaterThanOrEqualTo(config.RestoreDelay), "not before the delay");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "and wind up again, from the beginning");
        Assert.That(SwitchedOn(power.Injector!.Value), Is.True);
    }

    [Test]
    public async Task ASwitchPutBackByHandBeforeTheDelayCancelsTheCrewsSwitch()
    {
        var (ruleUid, mapUid, _, _) = await StartOverride(running: false);
        var power = SComp<KsRaidPowerComponent>(mapUid);
        await SetSwitch(power.Injector!.Value, false);
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).RestoreAt, Is.Not.Null, "precondition: the crew will switch it back on");

        await SetSwitch(power.Injector!.Value, true);
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).RestoreAt, Is.Null, "the power being back cancels it");
        Assert.That(SComp<KsRaidOverrideComponent>(ruleUid).RestoreDelay, Is.GreaterThan(TimeSpan.Zero));
    }
}
