#nullable enable
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Shared._KS14.Extraction;
using Content.Server._KS14.NPC.Repair;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Power;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The module's live technicians on a raid with the power grid: the spawner's mob walks to a dark district's strip and
///         puts it right, and a hostile in sight is fought before the job is taken up again. Content tests: without the module
///         they are ignored.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string TechnicianPrototypes = @"
# Something the technicians are hostile to, to be fought: no brain of its own, so it stands where it is put.
- type: entity
  parent: MobHuman
  id: KsTestRepairHostileMob
  components:
  - type: NpcFactionMember
    factions:
    - Syndicate
";

    // Not static: the spawner is module data, and the YAML linter validates every static id.
    private readonly EntProtoId _technicianSpawner = "KsRaidSpawnerOperativeNtTechnician";
    private readonly EntProtoId _hostileMob = "KsTestRepairHostileMob";

    /// <summary>
    ///     Metres: how far from the strip a technician is set down, so that it has to walk.
    /// </summary>
    private const float MinWalk = 6f;

    /// <summary>
    ///     Live delays are seconds each, the walk is across a room, and a fight comes first: the cap is generous.
    /// </summary>
    private const int TechnicianCapTicks = 7200;

    private async Task<EntityUid> SpawnTechnician(EntityUid raidMapUid, Vector2i tile)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, gridComponent, tile);
            SEntMan.SpawnAtPosition(_technicianSpawner, coordinates);
        });

        // The spawner makes its mob a tick or so after it is placed.
        var technician = EntityUid.Invalid;
        await WaitUntil(() => (technician = FindRepairCrew(raidMapUid)) != EntityUid.Invalid);
        Assert.That(technician, Is.Not.EqualTo(EntityUid.Invalid), "the technician spawner should make a repair crew member");
        return technician;
    }

    /// <summary>
    ///     A repair crew member on the raid map, or <see cref="EntityUid.Invalid"/> if there is none yet.
    /// </summary>
    private EntityUid FindRepairCrew(EntityUid raidMapUid)
    {
        var query = SEntMan.AllEntityQueryEnumerator<KsNpcRepairCrewComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == raidMapUid)
                return uid;
        }

        return EntityUid.Invalid;
    }

    /// <summary>
    ///     Whether the pathfinder has a poly on each of <paramref name="tiles"/> yet.
    /// </summary>
    private bool HasPolys(EntityUid raidMapUid, params Vector2i[] tiles)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var pathfindingSystem = SEntMan.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
        foreach (var tile in tiles)
        {
            if (pathfindingSystem.GetPoly(mapSystem.GridTileToLocal(raidMap.GridUid, gridComponent, tile)) == null)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     The free floor tile of another room, the pathfinder has a poly on, nearest to <see cref="MinWalk"/> metres from the
    ///         strip's APC: far enough to have to walk, and no farther than needed.
    /// </summary>
    private async Task<Vector2i> TileToWalkFrom(EntityUid raidMapUid, KsRaidStrip strip)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var found = default(Vector2i);
        var foundDistance = float.MaxValue;
        // The pathfinder builds its polys a little after the map is made: wait for the first.
        for (var attempt = 0; attempt < SettleCapTicks && foundDistance >= float.MaxValue; attempt++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
        {
            var pathfindingSystem = SEntMan.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var turfSystem = SEntMan.System<TurfSystem>();
            var apcPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(strip.Apc);
            for (var room = 0; room < raidMap.Rooms.Count; room++)
            {
                if (room == strip.Room)
                    continue;

                foreach (var tile in raidMap.Rooms[room].Tiles)
                {
                    var coordinates = mapSystem.GridTileToLocal(raidMap.GridUid, gridComponent, tile);
                    var distance = (SEntMan.System<SharedTransformSystem>().ToMapCoordinates(coordinates).Position - apcPosition).Length();
                    if (distance < MinWalk || distance >= foundDistance ||
                        turfSystem.IsTileBlocked(raidMap.GridUid, tile, CollisionGroup.MobMask, grid: gridComponent) ||
                        pathfindingSystem.GetPoly(coordinates) == null)
                        continue;

                    found = tile;
                    foundDistance = distance;
                }
            }
            });
        }

        Assert.That(foundDistance, Is.LessThan(float.MaxValue), "no room to set the technician down in");
        return found;
    }

    private float DistanceBetween(EntityUid first, EntityUid second)
    {
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        return (transformSystem.GetWorldPosition(first) - transformSystem.GetWorldPosition(second)).Length();
    }

    [Test]
    public async Task ATechnicianWalksToADarkDistrictAndClosesItsBreaker()
    {
        if (!SProtoMan.HasIndex(_technicianSpawner))
        {
            Assert.Ignore($"{_technicianSpawner} is module data and the module is not here.");
            return;
        }

        var raidMapUid = await MakeRaid(1);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var technician = await SpawnTechnician(raidMapUid, await TileToWalkFrom(raidMapUid, strip));
        var startDistance = 0f;
        await Server.WaitPost(() => startDistance = DistanceBetween(technician, strip.Apc));

        await Server.WaitPost(() => Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));

        var nearest = float.MaxValue;
        for (var tick = 0; tick < TechnicianCapTicks; tick++)
        {
            var live = false;
            await Server.WaitPost(() =>
            {
                nearest = MathF.Min(nearest, DistanceBetween(technician, strip.Apc));
                live = IsDistrictLive(raidMapUid, strip);
            });
            if (live)
                break;

            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ApcComponent>(strip.Apc).MainBreakerEnabled, Is.True, "the technician should close the breaker");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "the district should be live again");
            Assert.That(startDistance, Is.GreaterThanOrEqualTo(MinWalk), "it should start far from the strip");
            Assert.That(nearest, Is.LessThanOrEqualTo(SComp<KsNpcRepairCrewComponent>(technician).ReachRange), "it should have walked to the APC");
        });
    }

    /// <summary>
    ///     The generator is a solid machine on its own tile: the technician has to get within reach of it all the same.
    /// </summary>
    [Test]
    public async Task ATechnicianWalksToTheGeneratorAndSwitchesItOn()
    {
        if (!SProtoMan.HasIndex(_technicianSpawner))
        {
            Assert.Ignore($"{_technicianSpawner} is module data and the module is not here.");
            return;
        }

        var raidMapUid = await MakeRaid(1);
        var sectorStrip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var generatorUid = Generator(raidMapUid);

        // From a sector's room, as a live technician does: the doors between are dead while the generator is off.
        var start = FreeTilesNear(raidMapUid, sectorStrip)[0];
        await WaitUntil(() => HasPolys(raidMapUid, start));
        var technician = await SpawnTechnician(raidMapUid, start);
        var startDistance = 0f;
        await Server.WaitPost(() => startDistance = DistanceBetween(technician, generatorUid));

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false));
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));

        var nearest = float.MaxValue;
        for (var tick = 0; tick < TechnicianCapTicks; tick++)
        {
            var live = false;
            await Server.WaitPost(() =>
            {
                nearest = MathF.Min(nearest, DistanceBetween(technician, generatorUid));
                live = AllDistrictsLive(raidMapUid);
            });
            if (live)
                break;

            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            var reach = SComp<KsNpcRepairCrewComponent>(technician).ReachRange;
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "the technician should switch the generator on");
            Assert.That(AllDistrictsLive(raidMapUid), Is.True, "every district should be live again");
            Assert.That(startDistance, Is.GreaterThan(reach), "it should start out of reach");
            Assert.That(nearest, Is.LessThanOrEqualTo(reach), "it should have walked to the generator");
        });
    }

    [Test]
    public async Task ATechnicianFightsAHostileInSightFirstAndThenRepairs()
    {
        if (!SProtoMan.HasIndex(_technicianSpawner))
        {
            Assert.Ignore($"{_technicianSpawner} is module data and the module is not here.");
            return;
        }

        var raidMapUid = await MakeRaid(1);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var tiles = FreeTilesNear(raidMapUid, strip);

        // The pathfinder builds its polys a little after the map is made, and the technician is to set out from one.
        await WaitUntil(() => HasPolys(raidMapUid, tiles[^1], tiles[0]));
        var polysBuilt = false;
        await Server.WaitPost(() => polysBuilt = HasPolys(raidMapUid, tiles[^1], tiles[0]));
        Assert.That(polysBuilt, Is.True, "the pathfinder should have built its polys");
        var technician = await SpawnTechnician(raidMapUid, tiles[^1]);
        var hostile = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tiles[0]);
            hostile = SEntMan.SpawnAtPosition(_hostileMob, coordinates);
        });

        await Server.WaitPost(() => Server.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));

        int? hostileDeadTick = null;
        int? liveTick = null;
        for (var tick = 0; tick < TechnicianCapTicks && liveTick == null; tick++)
        {
            await Server.WaitPost(() =>
            {
                if (hostileDeadTick == null && SComp<MobStateComponent>(hostile).CurrentState == MobState.Dead)
                    hostileDeadTick = tick;

                if (IsDistrictLive(raidMapUid, strip))
                    liveTick = tick;
            });
            await Pair.RunTicksSync(1);
        }

        Assert.Multiple(() =>
        {
            Assert.That(hostileDeadTick, Is.Not.Null, "the technician should have shot the hostile");
            Assert.That(liveTick, Is.Not.Null, "the technician should have repaired the district after the fight, the hostile died at tick " + hostileDeadTick);
            Assert.That(hostileDeadTick, Is.LessThanOrEqualTo(liveTick!.Value), "the fight comes first");
        });
    }
}
