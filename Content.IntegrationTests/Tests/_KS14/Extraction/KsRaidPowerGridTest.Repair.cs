#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.NPC.Repair;
using Content.Server._KS14.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Power;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Repair crews on a raid with the power grid (<see cref="KsRaidRepairDispatchSystem"/>, <see cref="KsNpcRepairCrewSystem"/>): a district gone dark is put right by
///         the nearest living crew member already on the map, at its strip, with the acts of a player's hands; and by
///         nobody when nothing can be mended or nobody is left. Mechanism tests with a mob of this fixture's own, on the
///         public repair compound; the live technicians' kit and HTN are tested at the end.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string RepairPrototypes = @"
# Delays far shorter than a live technician's: the walk and the acts are what is tested, not how long they take.
- type: entity
  parent: MobHuman
  id: KsTestRepairCrewMob
  components:
  # The plant stands behind the core's access doors, as a technician's ID opens them, and a dark district's doors are dead:
  #   they are forced, as a technician forces them.
  - type: Access
    groups:
    - AllAccess
  - type: Prying
    pryPowered: false
  - type: HTN
    rootTask:
      task: KsRepairCrewCompound
    blackboard:
      NavInteract: !type:Bool
        true
      NavPry: !type:Bool
        true
  - type: KsNpcRepairCrew
    switchDelay: 0.3
    breakerDelay: 0.3
    mendDelay: 0.3
";

    private readonly EntProtoId _crewMob = "KsTestRepairCrewMob";
    private static readonly EntProtoId CableCoil = "CableHVStack10";

    /// <summary>
    ///     Far above what a walk across a room and three short acts take.
    /// </summary>
    private const int RepairCapTicks = 2400;

    private async Task WaitUntilRepaired(Func<bool> condition, int capTicks = RepairCapTicks)
    {
        for (var tick = 0; tick < capTicks; tick++)
        {
            var holds = false;
            await Server.WaitPost(() => holds = condition());
            if (holds)
                return;

            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     Free floor tiles of the strip's room, nearest to its middle machine first.
    /// </summary>
    private List<Vector2i> FreeTilesNear(EntityUid raidMapUid, KsRaidStrip strip)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var turfSystem = SEntMan.System<TurfSystem>();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var bounds = raidMap.Rooms[strip.Room].Bounds;
        var free = new List<Vector2i>();
        for (var x = bounds.Left; x < bounds.Right; x++)
        {
            for (var y = bounds.Bottom; y < bounds.Top; y++)
            {
                var tile = new Vector2i(x, y);
                if (!mapSystem.TryGetTileRef(raidMap.GridUid, gridComponent, tile, out var tileRef) ||
                    tileRef.Tile.IsEmpty ||
                    strip.Tiles.Contains(tile) ||
                    tile == strip.LeadTile ||
                    turfSystem.IsTileBlocked(raidMap.GridUid, tile, CollisionGroup.MobMask, grid: gridComponent))
                    continue;

                free.Add(tile);
            }
        }

        return free.OrderBy(tile => (tile - strip.Tiles[1]).LengthSquared).ToList();
    }

    /// <summary>
    ///     A crew member on <paramref name="tile"/> of the raid grid, with a coil of cable in its hand unless
    ///         <paramref name="withCable"/> is off.
    /// </summary>
    private EntityUid SpawnCrew(EntityUid raidMapUid, Vector2i tile, bool withCable = true)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, gridComponent, tile);
        var crewUid = SEntMan.SpawnAtPosition(_crewMob, coordinates);
        if (withCable)
            SEntMan.System<SharedHandsSystem>().PickupOrDrop(crewUid, SEntMan.SpawnAtPosition(CableCoil, coordinates));

        return crewUid;
    }

    private bool HasJob(EntityUid crewUid, KsRaidStrip strip)
    {
        return JobDistrict(crewUid) == strip.District;
    }

    /// <summary>
    ///     The district <paramref name="crewUid"/> was sent to, or null without a job.
    /// </summary>
    private int? JobDistrict(EntityUid crewUid)
    {
        return SEntMan.TryGetComponent<KsRaidRepairJobComponent>(crewUid, out var jobComponent) ? jobComponent.District : null;
    }

    /// <summary>
    ///     Whether <paramref name="crewUid"/> has a job, the generator's (which has no district) or a district's.
    /// </summary>
    private bool OnAJob(EntityUid crewUid)
    {
        return SEntMan.TryGetComponent<KsRaidRepairJobComponent>(crewUid, out var jobComponent) && jobComponent.RaidMap != null;
    }

    private EntityUid HeldCoil(EntityUid crewUid)
    {
        return SEntMan.System<SharedHandsSystem>().EnumerateHeld(crewUid).Single(held => SEntMan.HasComponent<StackComponent>(held));
    }

    /// <summary>
    ///     Two crew members in the strip's room, the first of them the nearer to the strip, and a raid map with every district
    ///         live: the nearer one, the farther one, and the strip.
    /// </summary>
    private async Task<(EntityUid Near, EntityUid Far, KsRaidStrip Strip, EntityUid RaidMap)> SetUpCrewAtSector(int seed, bool withCable = true)
    {
        var raidMapUid = await MakeRaid(seed);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var tiles = FreeTilesNear(raidMapUid, strip);
        Assert.That(tiles, Has.Count.GreaterThanOrEqualTo(2), "the strip's room has no free floor to stand on");

        EntityUid near = default, far = default;
        await Server.WaitPost(() =>
        {
            near = SpawnCrew(raidMapUid, tiles[0], withCable);
            far = SpawnCrew(raidMapUid, tiles[^1], withCable);
        });
        Assert.That((tiles[^1] - strip.Tiles[1]).LengthSquared, Is.GreaterThan((tiles[0] - strip.Tiles[1]).LengthSquared), "the room is too small to tell near from far");
        return (near, far, strip, raidMapUid);
    }

    [Test]
    public async Task ARelaySwitchedOffIsClosedAgainByTheNearestCrewMember()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "the relay should be closed again");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "the district should be live again");
            Assert.That(OnAJob(near), Is.False, "the job is over, and the crew member free");
            Assert.That(SEntMan.System<SharedTransformSystem>().GetWorldPosition(near), Is.Not.EqualTo(SEntMan.System<SharedTransformSystem>().GetWorldPosition(far)));
        });
    }

    [Test]
    public async Task ThePickIsTheNearestCrewMemberAndOnlyOneIsSent()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        var nearWent = false;
        var farWent = false;
        await WaitUntilRepaired(() =>
        {
            nearWent |= HasJob(near, strip);
            farWent |= HasJob(far, strip);
            return nearWent;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(nearWent, Is.True, "the nearer crew member should take the job");
            Assert.That(farWent, Is.False, "one crew member to a dark district, and the nearer one");
        });
    }

    /// <summary>
    ///     The crew member sent falls before it gets there: the job passes to the next one, who puts the district right.
    /// </summary>
    [Test]
    public async Task WhenTheOneSentFallsTheNextNearestTakesTheJob()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip) && HasJob(near, strip));
        await Server.WaitAssertion(() => Assert.That(HasJob(near, strip), Is.True, "precondition: the nearer one is sent first"));

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(near, MobState.Dead));
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasJob(near, strip), Is.False, "the fallen one has no job left");
            Assert.That(HasJob(far, strip), Is.True, "the job should pass to the next nearest living crew member");
        });

        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() => Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "the second one closes the relay"));
    }

    [Test]
    public async Task AnOpenBreakerIsClosedAgainByACrewMember()
    {
        var (_, _, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() => Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(strip.Apc).MainBreakerEnabled, Is.True, "the breaker should be closed again");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True);
        });
    }

    [Test]
    public async Task ACutLeadIsMendedWithTheCableTheCrewMemberCarries()
    {
        var (near, _, strip, raidMapUid) = await SetUpCrewAtSector(1);
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        Assert.That(strip.LeadTile, Is.Not.Null, "the sector's strip has a lead");

        var coilBefore = 0;
        await Server.WaitPost(() =>
        {
            coilBefore = SEntMan.GetComponent<StackComponent>(HeldCoil(near)).Count;
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), strip.LeadTile!.Value);
            var leads = new List<EntityUid>();
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == LeadCable.Id)
                    leads.Add(uid.Value);
            }

            Assert.That(leads, Is.Not.Empty, "the lead tile should hold a lead cable");
            foreach (var lead in leads)
                SEntMan.DeleteEntity(lead);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "mending the lead should bring the district back");
            Assert.That(SEntMan.GetComponent<StackComponent>(HeldCoil(near)).Count, Is.EqualTo(coilBefore - 1), "one length of its cable is used");
        });
    }

    [Test]
    public async Task ACrewMemberWithoutCableCannotMendTheLeadAndIsNotSent()
    {
        var (near, _, strip, raidMapUid) = await SetUpCrewAtSector(1, withCable: false);
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), strip.LeadTile!.Value);
            var leads = new List<EntityUid>();
            while (anchored.MoveNext(out var uid))
                leads.Add(uid.Value);

            foreach (var lead in leads)
            {
                if (SEntMan.GetComponent<MetaDataComponent>(lead).EntityPrototype?.ID == LeadCable.Id)
                    SEntMan.DeleteEntity(lead);
            }
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Pair.RunSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(OnAJob(near), Is.False, "nothing it could do, so nothing it was sent for");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False);
        });
    }

    [Test]
    public async Task AWreckedMachineStaysDeadAndNobodyIsSent([Values("apc", "substation", "relay")] string machine)
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() => SEntMan.DeleteEntity(machine switch { "apc" => strip.Apc, "substation" => strip.Substation, _ => strip.Relay }));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Pair.RunSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, $"a wrecked {machine} leaves the district dark");
            Assert.That(OnAJob(near), Is.False);
            Assert.That(OnAJob(far), Is.False);
        });
    }

    [Test]
    public async Task AnUnboltedApcStaysDeadWithItsBreakerOpen()
    {
        var (near, _, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() =>
        {
            Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false);
            SEntMan.System<SharedTransformSystem>().Unanchor(strip.Apc);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Pair.RunSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(strip.Apc).MainBreakerEnabled, Is.False, "an unbolted breaker is not for the crew to close");
            Assert.That(OnAJob(near), Is.False);
        });
    }

    [Test]
    public async Task WithNobodyAliveNothingIsRepaired()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);
        await Server.WaitPost(() =>
        {
            var mobStateSystem = SEntMan.System<MobStateSystem>();
            mobStateSystem.ChangeMobState(near, MobState.Dead);
            mobStateSystem.ChangeMobState(far, MobState.Dead);
            Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Pair.RunSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.False, "the dead do not repair");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False);
        });
    }

    [Test]
    public async Task ARemoteSwitchDispatchesNobody()
    {
        var (near, far, _, raidMapUid) = await SetUpCrewAtSector(1);
        var powerSystem = Server.System<KsRaidPowerSystem>();
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);

        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True));
            await WaitUntil(() => gridComponent.Strips.Values.All(strip => IsDistrictLive(raidMapUid, strip) == on));
            await Server.WaitAssertion(() =>
            {
                Assert.That(OnAJob(near), Is.False, $"switching {(on ? "on" : "off")} from afar is not for the crew");
                Assert.That(OnAJob(far), Is.False);
            });
        }
    }

    [Test]
    public async Task TwoDarkDistrictsAreTwoCrewMembersEach()
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var sectorStrip = FirstSectorStrip(gridComponent);
        var beltStrip = gridComponent.Strips[KsRaidDistricts.Belt];

        EntityUid sectorCrew = default, beltCrew = default;
        await Server.WaitPost(() =>
        {
            sectorCrew = SpawnCrew(raidMapUid, FreeTilesNear(raidMapUid, sectorStrip)[0]);
            beltCrew = SpawnCrew(raidMapUid, FreeTilesNear(raidMapUid, beltStrip)[0]);
            var switchSystem = Server.System<KsPowerSwitchSystem>();
            switchSystem.SetOn(sectorStrip.Relay, false);
            switchSystem.SetOn(beltStrip.Relay, false);
        });
        await WaitUntil(() => !IsDistrictLive(raidMapUid, sectorStrip) && !IsDistrictLive(raidMapUid, beltStrip));

        var sectorHeld = false;
        var beltHeld = false;
        await WaitUntilRepaired(() =>
        {
            sectorHeld |= HasJob(sectorCrew, sectorStrip);
            beltHeld |= HasJob(beltCrew, beltStrip);
            return IsDistrictLive(raidMapUid, sectorStrip) && IsDistrictLive(raidMapUid, beltStrip);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(sectorHeld && beltHeld, Is.True, "each district should have taken its own crew member");
            Assert.That(IsDistrictLive(raidMapUid, sectorStrip) && IsDistrictLive(raidMapUid, beltStrip), Is.True);
        });
    }
}
