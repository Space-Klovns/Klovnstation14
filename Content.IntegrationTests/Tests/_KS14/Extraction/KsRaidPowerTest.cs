#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Power.Components;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Light.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using PointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records <see cref="KsRaidPowerChangedEvent"/> on the server.
/// </summary>
public sealed partial class KsRaidPowerProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidPowerChangedEvent> Records = new();

    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        if (_netManager.IsServer)
            Records.Add(args);
    }
}

/// <summary>
///     A raid generated from a theme with power (mechanism test, <see cref="KsRaidTestPrototypes"/>' powered theme on the
///         cored test dungeon, with the atlas cabled up as the raid configs do): the plant always stands in a core room,
///         the generator room when there is one; the theme's feed is on the bus in powered zones and cut off
///         elsewhere; the zone lights of the unpowered zone need nothing; and switching the power from afar darkens and
///         restores the fed lights, raising the contract event each way.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPowerSystem))]
public sealed class KsRaidPowerTest : GameTest
{
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.PoweredRuleId;
    private readonly EntProtoId _workLight = KsRaidTestPrototypes.Ids.WorkLightId;

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    /// <summary>
    ///     Waits for the rule's next raid to open and for its power to come up, and returns its map.
    /// </summary>
    private async Task<EntityUid> WaitForRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await Pair.RunTicksSync(SettleTicks);
        return raidMapUid;
    }

    private async Task EndRaid(EntityUid ruleUid)
    {
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await Pair.RunTicksSync(1);
    }

    /// <summary>
    ///     Something with a power receiver has power while it needs none (the bus's doing) or some reaches it over a
    ///         cable; its own <c>Powered</c> is no use here, as a light without a working bulb draws nothing and counts
    ///         as powered with no supply at all. Something with only a light is on while its light is.
    /// </summary>
    private bool IsOn(EntityUid uid)
    {
        return SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiverComponent)
            ? !receiverComponent.NeedsPower || receiverComponent.NetworkLoad.ReceivingPower > 0f
            : SComp<PointLightComponent>(uid).Enabled;
    }

    private List<EntityUid> OnMap<T>(EntityUid mapUid) where T : IComponent
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                found.Add(uid);
        }

        return found;
    }

    [Test]
    public async Task PlantStandsInTheCoreAndFeedsThePoweredZones()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            var raidMapUid = await WaitForRaid(ruleUid);

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
                var power = SComp<KsRaidPowerComponent>(raidMapUid);
                var theme = SProtoMan.Index(raidMap.Theme);

                var sources = OnMap<KsPowerBusSourceComponent>(raidMapUid);
                Assert.That(sources, Has.Count.EqualTo(1), "a raid should have exactly one bus source");
                Assert.That(sources[0], Is.EqualTo(power.Injector));

                var room = raidMap.Rooms[power.PlantRoom];
                Assert.That(room.Role, Is.EqualTo(KsRaidRoomRole.Core), "the plant should stand in a core room");
                if (raidMap.GeneratorRoom is { } generatorRoom)
                    Assert.That(power.PlantRoom, Is.EqualTo(generatorRoom), "the plant should stand in the core's generator room");

                var grid = SComp<MapGridComponent>(raidMap.GridUid);
                var mapSystem = SEntMan.System<SharedMapSystem>();
                var generatorTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(power.Generator!.Value).Coordinates);
                var injectorTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(power.Injector!.Value).Coordinates);
                Assert.That(room.Tiles, Does.Contain(generatorTile).And.Contain(injectorTile), "both machines should stand on the room's floor");
                Assert.That((generatorTile - injectorTile).Length, Is.EqualTo(1f), "the generator should stand beside the injector");

                Assert.That(SEntMan.System<KsRaidPowerSystem>().IsPowered(raidMapUid), Is.True, "the facility should have power once the raid opens");

                // Every powered light by where it stands: on the bus and lit in a powered zone's room, cut off and dark
                // in an unpowered one's.
                var zoneOfRoomTile = new Dictionary<Vector2i, int>();
                foreach (var raidRoom in raidMap.Rooms)
                {
                    foreach (var tile in raidRoom.Tiles)
                    {
                        zoneOfRoomTile[tile] = raidRoom.Zone;
                    }
                }

                var fedInRooms = 0;
                foreach (var lightUid in OnMap<PoweredLightComponent>(raidMapUid))
                {
                    var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(lightUid).Coordinates);
                    var isLoad = SEntMan.HasComponent<KsPowerBusLoadComponent>(lightUid);
                    if (zoneOfRoomTile.TryGetValue(tile, out var zone))
                    {
                        Assert.That(isLoad, Is.EqualTo(theme.Zones[zone].Powered), $"a light in a zone {zone} room should be on the bus exactly if the zone is powered");
                        fedInRooms += isLoad ? 1 : 0;
                    }

                    Assert.That(IsOn(lightUid), Is.EqualTo(isLoad), "a light should have power exactly if it is fed, whatever the atlas cable under it carries");
                }

                var busLights = OnMap<KsPowerBusLoadComponent>(raidMapUid);
                Assert.That(busLights, Is.Not.Empty, "the core's corridor lights at least should be on the bus");
                Assert.That(busLights.All(IsOn), Is.True, "every bus load should be on while the plant runs");

                var workLights = OnMap<TransformComponent>(raidMapUid).Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _workLight.Id).ToList();
                Assert.That(workLights, Is.Not.Empty, "the unpowered zone's rooms should get their work lights");
                foreach (var lightUid in workLights)
                {
                    var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(lightUid).Coordinates);
                    Assert.That(theme.Zones[zoneOfRoomTile[tile]].Lights, Is.Not.Null, "work lights should stand only in zones that list them");
                }
            });

            await EndRaid(ruleUid);
        }
    }

    [Test]
    public async Task RemoteSwitchDarkensAndRestoresTheFedZones()
    {
        var probe = Server.System<KsRaidPowerProbeSystem>();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        List<EntityUid> busLights = new(), workLights = new();
        await Server.WaitPost(() =>
        {
            busLights = OnMap<KsPowerBusLoadComponent>(raidMapUid);
            workLights = OnMap<TransformComponent>(raidMapUid).Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _workLight.Id).ToList();
            probe.Records.Clear();
        });

        Assert.That(busLights, Is.Not.Empty, "precondition: the raid has fed lights");
        Assert.That(workLights, Is.Not.Empty, "precondition: the raid has work lights");

        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() =>
            {
                Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, "the generator should be there to switch");
            });

            await Pair.RunTicksSync(SettleTicks);
            await Server.WaitAssertion(() =>
            {
                var state = on ? "back on" : "off";
                Assert.That(powerSystem.IsPowered(raidMapUid), Is.EqualTo(on), $"the facility's power should be {state}");
                Assert.That(busLights.All(uid => IsOn(uid) == on), Is.True, $"every fed light should be {(on ? "lit" : "dark")} with the power {state}");
                Assert.That(workLights.All(uid => SComp<PointLightComponent>(uid).Enabled), Is.True, $"the work lights should stay lit with the power {state}");

                Assert.That(probe.Records, Has.Count.EqualTo(1), $"switching the power {state} should raise the raid power event once");
                Assert.That(probe.Records[0].RaidMapUid, Is.EqualTo(raidMapUid));
                Assert.That(probe.Records[0].RuleUid, Is.EqualTo(ruleUid));
                Assert.That(probe.Records[0].Powered, Is.EqualTo(on));
                probe.Records.Clear();
            });
        }

        await EndRaid(ruleUid);
    }
}
