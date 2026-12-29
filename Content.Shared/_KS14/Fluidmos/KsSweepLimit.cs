using Content.Shared.Atmos;

namespace Content.Shared._KS14.Fluidmos;

/// <summary>
///     How much of a <see cref="KsSweptLoad"/> can move before the pressures end further than the device meant them to. A
///         device works its flow out as if only gas moved, but the liquid coming along frees room where it leaves and takes it
///         up where it arrives, so the pressures move much further than that.
/// </summary>
/// <remarks>
///     A flow never ends further than its gas alone would have taken it, so a load without liquid is never limited.
/// </remarks>
public readonly struct KsSweepLimit
{
    /// <summary>
    ///     Bisection steps. The lower bound is taken, so more of them only mean moving a little more.
    /// </summary>
    private const int Iterations = 16;

    private readonly KsSweptLoad _load;
    private readonly GasMixture _receiver;
    private readonly float _receiverMoles;
    private readonly float _receiverCondensed;
    private readonly float _receiverHeatCapacity;

    public KsSweepLimit(KsSweptLoad load, GasMixture receiver, float receiverHeatCapacity)
    {
        _load = load;
        _receiver = receiver;
        _receiverMoles = receiver.KsGasAndVaporMoles;
        _receiverCondensed = receiver.Fluid?.CondensedUnits ?? 0f;
        _receiverHeatCapacity = receiverHeatCapacity;
    }

    /// <summary>
    ///     The most of the load, from 0 to 1, that leaves the receiver at or below <paramref name="highestPressure"/>. For
    ///         devices that force their flow.
    /// </summary>
    public float ToReceiverPressure(float highestPressure)
    {
        return Largest(source: null, MathF.Max(highestPressure, ReceiverPressure(1f, withLiquid: false)));
    }

    /// <summary>
    ///     The most of the load, from 0 to 1, that leaves <paramref name="source"/> at least
    ///         <paramref name="lowestDifference"/> kPa above the receiver. For flows that the pressures drive.
    /// </summary>
    /// <param name="source">What the whole load comes from.</param>
    /// <param name="lowestDifference">Negative if the device's own reckoning takes the source below the receiver.</param>
    public float ToPressureDifference(GasMixture source, float lowestDifference)
    {
        var gasAlone = SourcePressure(source, 1f, withLiquid: false) - ReceiverPressure(1f, withLiquid: false);
        return Largest(source, -MathF.Min(lowestDifference, gasAlone));
    }

    /// <summary>
    ///     The most that may move with the receiver no more than <paramref name="margin"/> above the source, or above a vacuum
    ///         with none.
    /// </summary>
    private float Largest(GasMixture? source, float margin)
    {
        if (Allowed(source, margin, 1f))
            return 1f;

        var low = 0f;
        var high = 1f;
        for (var i = 0; i < Iterations; i++)
        {
            var middle = (low + high) * 0.5f;
            if (Allowed(source, margin, middle))
                low = middle;
            else
                high = middle;
        }

        return low;
    }

    private bool Allowed(GasMixture? source, float margin, float share)
    {
        var sourcePressure = source != null ? SourcePressure(source, share, withLiquid: true) : 0f;
        return ReceiverPressure(share, withLiquid: true) <= sourcePressure + margin;
    }

    private float SourcePressure(GasMixture source, float share, bool withLiquid)
    {
        var condensed = source.Fluid?.CondensedUnits ?? 0f;
        if (withLiquid)
            condensed -= share * _load.LiquidUnits;

        return GasMixture.KsPressureOf(source.KsGasAndVaporMoles - share * _load.Moles, source.Temperature, source.Volume, condensed);
    }

    private float ReceiverPressure(float share, bool withLiquid)
    {
        var condensed = _receiverCondensed;
        var addedHeatCapacity = _load.GasHeatCapacity;
        var addedEnergy = _load.GasEnergy;
        if (withLiquid)
        {
            condensed += share * _load.LiquidUnits;
            addedHeatCapacity += _load.LiquidHeatCapacity;
            addedEnergy += _load.LiquidEnergy;
        }

        var heatCapacity = _receiverHeatCapacity + share * addedHeatCapacity;
        var temperature = heatCapacity > 0f
            ? (_receiver.Temperature * _receiverHeatCapacity + share * addedEnergy) / heatCapacity
            : _receiver.Temperature;

        return GasMixture.KsPressureOf(_receiverMoles + share * _load.Moles, temperature, _receiver.Volume, condensed);
    }
}
