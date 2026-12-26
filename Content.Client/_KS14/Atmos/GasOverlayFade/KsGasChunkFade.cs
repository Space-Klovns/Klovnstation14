using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using static Content.Shared.Atmos.EntitySystems.SharedGasTileOverlaySystem;

namespace Content.Client._KS14.Atmos.GasOverlayFade;

/// <summary>
///     What a gas overlay chunk looked like when its latest update arrived, so that overlays can blend
///         from that to the chunk's data. Only visual, and only exists while the blend is running.
/// </summary>
public sealed class KsGasChunkFade(int gasCount)
{
    private const int ChunkSize = Content.Shared.Atmos.EntitySystems.SharedGasTileOverlaySystem.ChunkSize;
    public const int TileCount = ChunkSize * ChunkSize;

    private readonly byte[] _fromFire = new byte[TileCount];
    private readonly byte[] _fromTemperature = new byte[TileCount];
    private readonly byte[] _fromOpacity = new byte[TileCount * gasCount];

    public float Age;
    public float Duration;

    /// <summary>
    ///     0 when the update has just arrived, 1 once the chunk's data is fully shown.
    /// </summary>
    public float Progress => Math.Min(Age / Duration, 1f);

    public byte FromFire(int tile) => _fromFire[tile];

    public byte Opacity(int tile, int gas, byte to)
    {
        return Blend(_fromOpacity[tile * gasCount + gas], to, Progress);
    }

    /// <summary>
    ///     Vacuum, walls and absent tiles are markers rather than temperatures, so those snap.
    /// </summary>
    public ThermalByte Temperature(int tile, ThermalByte to)
    {
        var from = _fromTemperature[tile];
        if (from > ThermalByte.TempResolution || to.Value > ThermalByte.TempResolution)
            return to;

        return new ThermalByte(Blend(from, to.Value, Progress) * ThermalByte.TempDegreeResolution);
    }

    private static byte Blend(byte from, byte to, float progress)
    {
        return (byte)(from + (to - from) * progress + 0.5f);
    }

    /// <summary>
    ///     Records what is currently shown for <paramref name="old"/> as the start of a blend towards
    ///         <paramref name="next"/>.
    /// </summary>
    /// <param name="running">Whether this already holds a blend towards <paramref name="old"/>.</param>
    /// <returns>Whether anything differs, so there is something to blend.</returns>
    public bool Begin(GasOverlayChunk old, GasOverlayChunk next, bool running)
    {
        var changed = false;
        for (var tile = 0; tile < TileCount; tile++)
        {
            var oldData = old.TileData[tile];
            var newData = next.TileData[tile];

            var fire = running && Progress < 0.5f ? _fromFire[tile] : oldData.FireState;
            var temperature = GetTemperature(oldData);
            if (running)
                temperature = Temperature(tile, temperature);

            var newTemperature = GetTemperature(newData);
            changed |= fire != newData.FireState;
            changed |= temperature != newTemperature
                && temperature.Value <= ThermalByte.TempResolution
                && newTemperature.Value <= ThermalByte.TempResolution;

            for (var gas = 0; gas < gasCount; gas++)
            {
                var opacity = oldData.Opacity?[gas] ?? 0;
                if (running)
                    opacity = Opacity(tile, gas, opacity);

                _fromOpacity[tile * gasCount + gas] = opacity;
                changed |= opacity != (newData.Opacity?[gas] ?? 0);
            }

            _fromFire[tile] = fire;
            _fromTemperature[tile] = temperature.Value;
        }

        Age = 0f;
        return changed;
    }

    private static ThermalByte GetTemperature(in GasOverlayData data)
    {
        // A tile with no data has a zeroed temperature byte, which would otherwise read as 0 K.
        return data.Opacity == null ? new ThermalByte() : data.ByteGasTemperature;
    }
}
