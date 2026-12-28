#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Unlinked vapor in tile air: it spreads until it is even, moves with the air, and none of it is made or lost. Several
///         of these hang on a single line of ours in an upstream file, which their messages name.
/// </summary>
[TestOf(typeof(KsTileVaporSystem))]
public sealed class KsTileVaporTests : KsTileVaporTestBase
{
    [Test]
    public async Task CalmAirSpreadsVaporUntilItIsEven()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            Add(room, new Vector2i(0, 0), Ethanol, 2f);
            Add(room, new Vector2i(4, 4), Benzene, 2f);
            Cycle(room, 1);
            Assert.That(Awake(room), Is.GreaterThan(0),
                "Nothing woke a calm tile's vapor: AtmosphereSystem.LINDA.cs RemoveActiveTile lost its call to KsWakeTileVapor.");
            Cycle(room, 1);
            Assert.That(Moles(Air(room, new Vector2i(1, 0)), Ethanol), Is.GreaterThan(0f),
                "Vapor never left its tile: AtmosphereSystem.Processing.cs ProcessActiveTiles lost its call to KsProcessTileVapor.");

            Cycle(room, 300);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Total(room, Ethanol), Is.EqualTo(2f).Within(Rounding), "Spreading made or lost vapor.");
                Assert.That(Total(room, Benzene), Is.EqualTo(2f).Within(Rounding), "Spreading made or lost vapor.");
                foreach (var key in new[] { Ethanol, Benzene })
                {
                    Assert.That(Inside().Select(indices => Moles(Air(room, indices), key)), Has.All.EqualTo(2f / (RoomSize * RoomSize)).Within(15).Percent,
                        "Two clouds of equal size did not mix evenly.");
                }
            }

            Cycle(room, 5);
            Assert.That(Awake(room), Is.Zero, "Even vapor keeps its tiles awake.");
        });
    }

    /// <summary>
    ///     With LINDA and the wind off, so nothing but the vapor carries heat: enough of it to outweigh the air.
    /// </summary>
    [Test]
    public async Task VaporTakesItsHeatAlong()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            Air(room, new Vector2i(2, 2)).Temperature = 290f;
            Add(room, new Vector2i(2, 2), Ethanol, 300f);
            var before = Energy(room);
            for (var i = 0; i < 100; i++)
            {
                Vapor.Wake(room.Owner, room.Comp1.Tiles[new Vector2i(2, 2)]);
                Vapor.StartCycle(room.Owner);
                Vapor.Continue(room.Owner, 100000 + i, int.MaxValue);
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moles(Air(room, new Vector2i(2, 2)), Ethanol), Is.LessThan(100f), "The vapor never spread, so this shows nothing.");
                Assert.That(Energy(room), Is.EqualTo(before).Within(0.001).Percent, "Vapor spreading made or lost heat.");
            }
        });
    }

    [Test]
    public async Task WindCarriesVaporWithoutLosingOrAllocating()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            long Blow()
            {
                var allocated = 0L;
                for (var i = 0; i < 60; i++)
                {
                    // Gas alone is squeezed from side to side, so every cycle has wind.
                    foreach (var indices in Inside())
                    {
                        Air(room, indices).SetMoles(Gas.Nitrogen, indices.X < 2 == (i % 2 == 0) ? 300f : 20f);
                    }

                    var start = GC.GetAllocatedBytesForCurrentThread();
                    Cycle(room, 1);
                    if (i >= 20)
                        allocated += GC.GetAllocatedBytesForCurrentThread() - start;
                }

                return allocated;
            }

            var dry = Blow();
            foreach (var indices in Inside())
            {
                Add(room, indices, Ethanol, 1f);
            }

            var laden = Blow();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Total(room, Ethanol), Is.EqualTo(RoomSize * RoomSize).Within(0.01f), "Wind made or lost vapor.");
                Assert.That(laden, Is.LessThan(dry * 1.25),
                    "Wind makes a new vapor table for every packet: AtmosphereSystem.Monstermos.cs FinalizeEq lost its call to KsMoveTileAir, or GasMixture.cs CopyFrom its call to KsCopyFluid.");
            }
        });
    }

    [Test]
    public async Task ATileOpeningUpCopiesNoVapor()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var wallUid = Pair.Server.EntMan.SpawnEntity(WallPrototype, new EntityCoordinates(room.Owner, 2.5f, 2.5f));
            Cycle(room, 2);
            foreach (var indices in Inside().Where(indices => indices != new Vector2i(2, 2)))
            {
                Add(room, indices, Ethanol, 1f);
            }

            var before = Total(room, Ethanol);
            // Opened as a door is: air is only made up for something airtight that is still there.
            Pair.Server.System<AirtightSystem>().SetAirblocked((wallUid, Pair.Server.EntMan.GetComponent<AirtightComponent>(wallUid)), false);
            Cycle(room, 3);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moles(Air(room, new Vector2i(2, 2)), Ethanol), Is.GreaterThan(0f), "The vapor never reached the opened tile.");
                Assert.That(Total(room, Ethanol), Is.EqualTo(before).Within(Rounding),
                    "Opening a door made vapor: AtmosphereSystem.GridAtmosphere.cs GridFixTileVacuum no longer drops the new tile's copy.");
            }
        });
    }

    [Test]
    public async Task SpaceEmptiesTheRoom()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                Add(room, indices, Ethanol, 1f);
            }

            Maps.SetTile((room.Owner, room.Comp3), new Vector2i(2, 2), Tile.Empty);
            Cycle(room, 200);
            Assert.That(Total(room, Ethanol), Is.LessThan(0.05f), "A hole to space left the vapor behind.");
        });
    }

    /// <summary>
    ///     Through a locker, a map save and a grid split, one after the other.
    /// </summary>
    [Test]
    public async Task VaporSurvivesLockersSavesAndSplits()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            foreach (var indices in Inside())
            {
                Add(room, indices, Ethanol, 1f);
            }

            var total = Total(room, Ethanol);
            var storageSystem = server.System<SharedEntityStorageSystem>();
            var lockerUid = server.EntMan.SpawnEntity(LockerPrototype, new EntityCoordinates(room.Owner, 1.5f, 1.5f));
            var storageComponent = server.EntMan.GetComponent<EntityStorageComponent>(lockerUid);
            storageSystem.OpenStorage((lockerUid, storageComponent));
            storageSystem.CloseStorage((lockerUid, storageComponent));
            Assert.That(Moles(storageComponent.Air, Ethanol), Is.GreaterThan(0f), "The locker took no vapor with its air.");
            Assert.That(Total(room, Ethanol) + Moles(storageComponent.Air, Ethanol), Is.EqualTo(total).Within(Rounding), "Closing a locker lost vapor.");
            storageSystem.OpenStorage((lockerUid, storageComponent));
            Assert.That(Total(room, Ethanol), Is.EqualTo(total).Within(Rounding), "Opening a locker lost vapor.");
            server.EntMan.DeleteEntity(lockerUid);

            var path = new ResPath("/ks_tile_vapor_test.yml");
            var loaderSystem = server.System<MapLoaderSystem>();
            Add(room, new Vector2i(0, 0), Benzene, 2f);
            Assert.That(loaderSystem.TrySaveGrid(room.Owner, path));
            Maps.CreateMap(out var mapId);
            Assert.That(loaderSystem.TryLoadGrid(mapId, path, out var loadedGrid));
            var loaded = Resolve(loadedGrid!.Value.Owner);
            Atmosphere.SetAtmosphereSimulation((loaded.Owner, loaded.Comp1), false);
            Assert.That(Total(loaded, Ethanol), Is.EqualTo(total).Within(Rounding), "A saved grid came back without its vapor.");
            Cycle(loaded, 3);
            Assert.That(Moles(Air(loaded, new Vector2i(1, 0)), Benzene), Is.GreaterThan(0f), "Loaded vapor never woke.");

            // Cuts the two rightmost columns off with their walls. The cut column's own air goes to space.
            for (var y = -1; y <= RoomSize; y++)
            {
                Maps.SetTile((loaded.Owner, loaded.Comp3), new Vector2i(2, y), Tile.Empty);
            }

            // Where the piece's vapor goes is where its gas goes, whatever upstream does with that.
            var pieces = 0;
            var splitEthanol = 0d;
            var splitOxygen = 0d;
            var query = server.EntMan.AllEntityQueryEnumerator<GridAtmosphereComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapID != mapId || uid == loaded.Owner)
                    continue;

                pieces++;
                foreach (var indices in Inside())
                {
                    var air = Atmosphere.GetGridTileMixture(uid, indices);
                    splitEthanol += Moles(air, Ethanol);
                    splitOxygen += air?.GetMoles(Gas.Oxygen) ?? 0f;
                }
            }

            Assert.That(pieces, Is.EqualTo(1), "The grid never split, so this shows nothing.");
            Assert.That(splitEthanol, Is.EqualTo(splitOxygen / Atmospherics.OxygenMolesStandard).Within(0.05d),
                $"The piece that split off did not get its vapor and gas alike: {splitOxygen} mol of oxygen.");
        });
    }

    [Test]
    public async Task ADryRoomPaysNothing()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            Cycle(room, 5);
            Assert.That(Pair.Server.EntMan.HasComponent<KsTileVaporComponent>(room.Owner), Is.False, "A dry grid keeps vapor state.");
            Assert.That(room.Comp1.Tiles.Values.All(tile => tile.Air?.Fluid == null), "A dry tile holds a vapor table.");
        });
    }

    [Test]
    public async Task TheCvarStopsVaporAndStartsItAgain()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitPost(() => Pair.Server.CfgMan.SetCVar(KsCCVars.AtmosTileVapor, false));
        await Pair.Server.WaitAssertion(() =>
        {
            Add(room, new Vector2i(0, 0), Ethanol, 2f);
            Cycle(room, 20);
            Assert.That(Moles(Air(room, new Vector2i(0, 0)), Ethanol), Is.EqualTo(2f), "Vapor spread with the cvar off.");
            Cycle(room, 5);
        });
        await Pair.Server.WaitPost(() => Pair.Server.CfgMan.SetCVar(KsCCVars.AtmosTileVapor, true));
        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(Awake(room), Is.GreaterThan(0), "Switching the cvar back on woke nothing.");
            Cycle(room, 3);
            Assert.That(Moles(Air(room, new Vector2i(1, 0)), Ethanol), Is.GreaterThan(0f), "Vapor stayed put with the cvar back on.");
        });
    }

    [Test]
    public void OnlyVaporGoesIntoTileAir()
    {
        var liquid = new KsFluidMixture();
        liquid.AddLiquid(Ethanol, 1f);
        var vapor = new KsFluidMixture();
        vapor.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, 1f));
        var tile = new GasMixture(Atmospherics.CellVolume);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(tile.KsTryAddFluid(liquid), Is.False, "Tile air took liquid.");
            Assert.That(GasMixture.SpaceGas.KsTryAddFluid(vapor), Is.False, "Immutable air took vapor.");
            Assert.That(tile.KsTryAddFluid(vapor), "Tile air refused vapor.");
        }

        var copy = new GasMixture(tile);
        var table = copy.Fluid;
        tile.Fluid!.SetAmount(Benzene, new KsFluidAmount(0f, 0f, 2f));
        copy.CopyFrom(tile);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy.Fluid, Is.EqualTo(tile.Fluid).And.Not.SameAs(tile.Fluid), "GasMixture.cs CopyFrom lost its call to KsCopyFluid: a copy misses its fluid.");
            Assert.That(copy.Fluid, Is.SameAs(table), "GasMixture.cs CopyFrom lost its call to KsCopyFluid: each cycle's archive of a tile makes a new table.");
        }
    }
}
