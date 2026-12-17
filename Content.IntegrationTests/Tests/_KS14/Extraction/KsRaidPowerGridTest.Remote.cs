#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Power;
using Content.Server._KS14.Extraction.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Power;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records <see cref="KsRaidDistrictPowerChangedEvent"/> on the server.
/// </summary>
public sealed partial class KsRaidDistrictPowerProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidDistrictPowerChangedEvent> Records = new();

    [SubscribeLocalEvent]
    private void OnDistrictPowerChanged(ref KsRaidDistrictPowerChangedEvent args)
    {
        if (_netManager.IsServer)
            Records.Add(args);
    }
}

/// <summary>
///     Remote switching and the district event on a raid with the power grid (<c>TrySwitchPower</c>): every district's
///         chain follows, the cause is each district's own, and a remote restore undoes switches and breakers but never
///         a cut cable.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    private KsRaidStrip FirstSectorStrip(KsRaidPowerGridComponent gridComponent)
    {
        return gridComponent.Strips.Values.OrderBy(strip => strip.District).First(strip => strip.District >= 0);
    }

    private List<(int District, bool Powered, KsRaidPowerChangeCause Cause)> Seen(KsRaidDistrictPowerProbeSystem probe)
    {
        return probe.Records.Select(record => (record.District, record.Powered, record.Cause)).OrderBy(record => record.District).ToList();
    }

    [Test]
    public async Task DistrictEventsCarryTheirOwnCause()
    {
        var raidMapUid = await MakeRaid(1);
        var probe = Server.System<KsRaidDistrictPowerProbeSystem>();
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var strip = FirstSectorStrip(gridComponent);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        // By hand at the strip: that district alone, and it is the plant's doing.
        await Server.WaitPost(() =>
        {
            probe.Records.Clear();
            Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() => Assert.That(Seen(probe), Is.EqualTo(new[] { (strip.District, false, KsRaidPowerChangeCause.Plant) }), "a hand on the relay is the plant's"));

        // From afar: the relay is closed again and the district's event says so.
        await Server.WaitPost(() =>
        {
            probe.Records.Clear();
            Assert.That(powerSystem.TrySwitchPower(raidMapUid, true), Is.True);
        });
        await WaitUntil(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "switching on from afar should close the relay");
            Assert.That(Seen(probe), Is.EqualTo(new[] { (strip.District, true, KsRaidPowerChangeCause.Remote) }));
        });

        // The generator from afar: every district goes, each one's change a remote one, and back.
        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() =>
            {
                probe.Records.Clear();
                Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True);
            });
            await WaitUntil(() => gridComponent.Strips.Values.All(other => IsDistrictLive(raidMapUid, other) == on));
            await Server.WaitAssertion(() =>
            {
                var expected = gridComponent.Strips.Keys.OrderBy(district => district).Select(district => (district, on, KsRaidPowerChangeCause.Remote)).ToList();
                Assert.That(Seen(probe), Is.EqualTo(expected), $"switching {(on ? "on" : "off")} from afar should be every district's remote change");
            });
        }
    }

    [Test]
    public async Task AnOpenBreakerAndRelayAreReclosedByARemoteRestore()
    {
        var raidMapUid = await MakeRaid(1);
        var probe = Server.System<KsRaidDistrictPowerProbeSystem>();
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));

        await Server.WaitPost(() => Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() => Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, "an open breaker should put the district down"));

        await Server.WaitPost(() =>
        {
            Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
            probe.Records.Clear();
            Assert.That(Server.System<KsRaidPowerSystem>().TrySwitchPower(raidMapUid, true), Is.True);
        });
        await WaitUntil(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(strip.Apc).MainBreakerEnabled, Is.True, "a remote restore should re-close the breaker");
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "a remote restore should re-close the relay");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True);
            Assert.That(Seen(probe), Is.EqualTo(new[] { (strip.District, true, KsRaidPowerChangeCause.Remote) }));
        });
    }

    [Test]
    public async Task SwitchingOffFromAfarLeavesTheStripsAlone()
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidPowerSystem>().TrySwitchPower(raidMapUid, false), Is.True));
        await WaitUntil(() => gridComponent.Strips.Values.All(strip => !IsDistrictLive(raidMapUid, strip)));
        await Server.WaitAssertion(() =>
        {
            foreach (var strip in gridComponent.Strips.Values)
            {
                Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "off from afar is the generator's switch alone");
                Assert.That(SComp<ApcComponent>(strip.Apc).MainBreakerEnabled, Is.True);
            }
        });
    }

    [Test]
    public async Task ACutLeadStaysDeadAfterARemoteRestore()
    {
        var raidMapUid = await MakeRaid(1);
        var probe = Server.System<KsRaidDistrictPowerProbeSystem>();
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var strip = gridComponent.Strips.Values.OrderBy(candidate => candidate.District).First(candidate => candidate.LeadTile != null);

        EntityUid leadUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(raidMap.GridUid, grid, strip.LeadTile!.Value);
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == LeadCable.Id)
                    leadUid = uid.Value;
            }

            SEntMan.DeleteEntity(leadUid);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));

        // The relay and the breaker opened too, as a saboteur would: those come back, the cable does not.
        await Server.WaitPost(() =>
        {
            Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
            Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false);
            probe.Records.Clear();
            Assert.That(Server.System<KsRaidPowerSystem>().TrySwitchPower(raidMapUid, true), Is.True);
        });

        // Past the remote switch's window, so the mend below is not taken for it.
        var window = SProtoMan.Index(_theme).Power!.RemoteSwitchWindow.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, (float) (window * 1.5 + 1)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "the relay should be closed again");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, "a remote restore must not mend a cut lead");
            Assert.That(probe.Records.Where(record => record.District == strip.District), Is.Empty, "a district that stayed dead raises no event");
        });

        // Mended by hand: the district comes up, and that is the plant's doing, not the earlier remote switch's.
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            SEntMan.SpawnAtPosition(LeadCable, mapSystem.GridTileToLocal(raidMap.GridUid, grid, strip.LeadTile!.Value));
        });
        await WaitUntil(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Seen(probe), Is.EqualTo(new[] { (strip.District, true, KsRaidPowerChangeCause.Plant) }), "the district came back by a mended cable, not the remote restore");
        });
    }
}
