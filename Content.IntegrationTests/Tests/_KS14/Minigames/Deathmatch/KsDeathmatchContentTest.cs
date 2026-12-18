#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Gravity;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Station;
using Content.Shared.Warps;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>The shipped deathmatch content is set up so a match can use it.</summary>
[TestFixture]
public sealed class KsDeathmatchContentTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task EveryMapLoadsWithSpawnsAirGravityAndAWarpPoint()
    {
        var maps = Server.ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().ToList();
        Assert.That(maps, Is.Not.Empty);

        await Server.WaitPost(() =>
        {
            var mapLoader = Server.EntMan.System<MapLoaderSystem>();
            var atmosphere = Server.EntMan.System<AtmosphereSystem>();
            var mapSystem = Server.EntMan.System<SharedMapSystem>();

            foreach (var proto in maps)
            {
                var options = DeserializationOptions.Default with { InitializeMaps = true };
                Assert.That(mapLoader.TryLoadMap(proto.MapPath, out var map, out var grids, options), $"{proto.ID} loads");
                Assert.That(grids, Has.Count.EqualTo(1), $"{proto.ID} has one grid");
                var grid = grids!.Single();

                var spawns = 0;
                var spawnQuery = Server.EntMan.EntityQueryEnumerator<KsDeathmatchSpawnPointComponent, TransformComponent>();
                while (spawnQuery.MoveNext(out _, out var xform))
                {
                    if (xform.MapUid == map!.Value.Owner)
                        spawns++;
                    Assert.That(mapSystem.TryGetTileRef(grid, grid.Comp, xform.Coordinates, out var tile) && !tile.Tile.IsEmpty,
                        $"{proto.ID}: a spawn point stands on floor");
                    var air = atmosphere.GetTileMixture(grid.Owner, null, mapSystem.CoordinatesToTile(grid, grid.Comp, xform.Coordinates));
                    Assert.That(air?.TotalMoles ?? 0, Is.GreaterThan(0), $"{proto.ID}: a spawn point has air");
                }
                Assert.That(spawns, Is.GreaterThanOrEqualTo(proto.MaxPlayers), $"{proto.ID}: a spawn point per player");

                var warps = 0;
                var warpQuery = Server.EntMan.EntityQueryEnumerator<WarpPointComponent, TransformComponent>();
                while (warpQuery.MoveNext(out _, out var warp, out var xform))
                {
                    if (xform.MapUid == map!.Value.Owner)
                        warps++;
                }
                Assert.That(warps, Is.EqualTo(1), $"{proto.ID}: one warp point to watch from");

                Assert.That(Server.EntMan.GetComponent<GravityComponent>(grid.Owner).Enabled, $"{proto.ID}: gravity is on");
                Server.EntMan.DeleteEntity(map!.Value.Owner);
            }
        });
    }

    [Test]
    public async Task EveryLoadoutEquipsAHuman()
    {
        var human = new EntProtoId("MobHuman");
        await Server.WaitAssertion(() =>
        {
            var stationSpawning = Server.EntMan.System<SharedStationSpawningSystem>();
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            mapSystem.CreateMap(out var mapId);
            var coordinates = new MapCoordinates(0, 0, mapId);

            var maps = Server.ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().ToList();
            foreach (var map in maps)
            {
                Assert.That(map.Loadouts, Is.Not.Empty, $"{map.ID} offers loadouts");
                Assert.That(map.MinPlayers, Is.LessThanOrEqualTo(map.MaxPlayers));
                foreach (var loadoutId in map.Loadouts)
                {
                    var loadout = Server.ProtoMan.Index(loadoutId);
                    var mob = Server.EntMan.SpawnEntity(human, coordinates);
                    stationSpawning.EquipStartingGear(mob, loadout.Gear);
                    Server.EntMan.DeleteEntity(mob);
                }
            }
        });
    }

    private readonly ProtoId<KsMinigamePrototype> _deathmatch = "KsDeathmatch";

    [Test]
    public void DeathmatchReplacesVoxWithAPlayableSpecies()
    {
        var rules = Server.ProtoMan.Index(_deathmatch).CharacterCopy;
        Assert.That(rules.ReplacedSpecies, Does.Contain(new ProtoId<SpeciesPrototype>("Vox")));
        Assert.That(rules.FallbackSpecies, Is.Not.Null);
        Assert.That(rules.ReplacedSpecies, Does.Not.Contain(rules.FallbackSpecies!.Value));
        Assert.That(Server.ProtoMan.Index(rules.FallbackSpecies.Value).RoundStart, "the fallback species is playable");
    }

    [Test]
    public void TheMatchEndDelayIsShortEnoughForTheCelebration()
    {
        Assert.That(Server.ProtoMan.Index(_deathmatch).EndDelay.TotalSeconds, Is.LessThanOrEqualTo(2.5), "the fanfare and confetti fit in the delay");
    }
}
