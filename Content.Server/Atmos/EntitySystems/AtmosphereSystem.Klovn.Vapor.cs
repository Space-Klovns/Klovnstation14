using Content.Server._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Map.Components;

namespace Content.Server.Atmos.EntitySystems;

/// <summary>
///     KS14: where atmos meets the vapor in its tiles. <see cref="KsTileVaporSystem"/> spreads it.
/// </summary>
public sealed partial class AtmosphereSystem
{
    [Dependency] private KsTileVaporSystem _ksTileVaporSystem = default!;

    /// <summary>
    ///     The vapor of the packet <see cref="KsMoveTileAir"/> is moving, kept between calls for its table. Empty outside one.
    /// </summary>
    private readonly KsFluidMixture _ksPacketVapor = new();

    /// <summary>
    ///     The vapor's own part of the active tiles stage, after LINDA's.
    /// </summary>
    /// <returns>False if it ran out of time, to go on from there next tick.</returns>
    private bool KsProcessTileVapor(Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent)
    {
        if (!_ksTileVaporSystem.Enabled)
            return true;

        if (!_ksTileVaporSystem.IsMidCycle(ent.Owner))
        {
            // Wind carries vapor onto tiles that hadn't any. The ones LINDA let go of were woken as it did.
            foreach (var tile in ent.Comp1.ActiveTiles)
            {
                KsWakeTileVapor(tile);
            }

            _ksTileVaporSystem.StartCycle(ent.Owner, ent.Comp1.UpdateCounter);
        }

        while (!_ksTileVaporSystem.Continue(ent.Owner, ent.Comp1.UpdateCounter, LagCheckIterations))
        {
            if (_simulationStopwatch.Elapsed.TotalMilliseconds >= AtmosMaxProcessTime)
                return false;
        }

        return true;
    }

    private void KsWakeTileVapor(TileAtmosphere tile)
    {
        if (tile.Air is { Fluid: not null, Immutable: false })
            _ksTileVaporSystem.Wake(tile.GridIndex, tile);
    }

    /// <returns>What a tile's air holds besides gas, or null if nothing. Unlike <see cref="GetTileMixture"/>, for asking often.</returns>
    public KsFluidMixture? KsGetTileFluid(GridAtmosphereComponent gridAtmosphereComponent, Vector2i indices)
    {
        return gridAtmosphereComponent.Tiles.TryGetValue(indices, out var tile) ? tile.Air?.Fluid : null;
    }

    /// <returns>The tile at a position if its air holds vapor and can change, or else null.</returns>
    public TileAtmosphere? KsGetVaporTile(GridAtmosphereComponent gridAtmosphereComponent, Vector2i indices)
    {
        return gridAtmosphereComponent.Tiles.TryGetValue(indices, out var tile) && tile.Air is { Fluid: not null, Immutable: false } ? tile : null;
    }

    /// <summary>
    ///     Wakes every tile holding vapor, for when its spreading is switched back on.
    /// </summary>
    public void KsWakeAllTileVapor()
    {
        var query = AllEntityQuery<GridAtmosphereComponent>();
        while (query.MoveNext(out var gridAtmosphereComponent))
        {
            foreach (var tile in gridAtmosphereComponent.Tiles.Values)
            {
                KsWakeTileVapor(tile);
            }
        }
    }

    /// <summary>
    ///     <c>Merge(receiver.Air, giver.Air.Remove(moles))</c>, without a new vapor table for every packet of wind, and waking
    ///         the receiver, which atmos may leave asleep.
    /// </summary>
    private void KsMoveTileAir(TileAtmosphere giver, TileAtmosphere receiver, float moles)
    {
        var air = giver.Air!;
        if (air.Fluid is not { } fluid)
        {
            Merge(receiver.Air!, air.Remove(moles));
            return;
        }

        var ratio = moles / air.TransferMoles;
        air.Fluid = null;
        var packet = air.RemoveRatio(ratio);
        fluid.RemoveRatioInto(_ksPacketVapor, ratio);
        if (!fluid.IsEmpty)
            air.Fluid = fluid;

        if (!_ksPacketVapor.IsEmpty)
            packet.Fluid = _ksPacketVapor;

        Merge(receiver.Air!, packet);
        _ksPacketVapor.Clear();
        KsWakeTileVapor(receiver);
    }
}
