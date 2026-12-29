using Content.Shared.Atmos;

namespace Content.Shared._KS14.Fluidmos;

/// <content>
///     Vapor spreading between two tiles' tables, and its traces fading.
/// </content>
public sealed partial class KsFluidReagentTable
{
    /// <summary>
    ///     Moves every reagent's vapor towards the side with less of it, by its own difference over <paramref name="divisor"/>.
    ///         A null side is immutable air: it holds none, and takes what it is given without changing.
    /// </summary>
    /// <param name="minimumMoles">Least vapor worth starting a reagent on a side without it, and least difference worth another share.</param>
    /// <param name="settledRatio">Difference, as a share of both sides' vapor, under which they count as even.</param>
    /// <param name="propertiesSystem">Given when the sides differ in temperature, to add up the heat capacity that moved.</param>
    public static KsVaporShare ShareVapor(KsFluidReagentTable? first, KsFluidReagentTable? second, float divisor,
        float minimumMoles, float settledRatio, KsFluidmosPropertiesSystem? propertiesSystem)
    {
        var pass = new SharePass(divisor, minimumMoles, settledRatio, propertiesSystem);
        // What the first loop starts on the second side is even already, so only what was there before is gone over.
        var secondCount = second?._count ?? 0;

        for (var i = 0; first != null && i < first._count; i++)
        {
            pass.Move(first, i, second, second?.IndexOf(first._keys[i]) ?? -1, first._keys[i]);
        }

        for (var j = 0; j < secondCount; j++)
        {
            var key = second!._keys[j];
            if (first == null || first.IndexOf(key) < 0)
                pass.Move(first, -1, second, j, key);
        }

        if (pass.Moved)
        {
            first?.RecountVapor();
            second?.RecountVapor();
        }

        return pass.Result;
    }

    /// <summary>
    ///     Takes <paramref name="fadedUnits"/> off every reagent whose vapor is worth less than <paramref name="traceUnits"/>.
    /// </summary>
    /// <returns>Whether any such trace is left.</returns>
    public bool FadeVaporTraces(float traceUnits, float fadedUnits, KsFluidmosPropertiesSystem propertiesSystem)
    {
        var faded = false;
        var left = false;
        // Backwards, as dropping one moves the last into its place.
        for (var i = _count - 1; i >= 0; i--)
        {
            // An unlinked reagent is a mole or less to the unit, so more moles than that are no trace, without looking it up.
            if (_vapor[i] <= 0f || _vapor[i] >= traceUnits)
                continue;

            var molesPerUnit = propertiesSystem.GetMolesPerUnit(_keys[i].Prototype);
            if (_vapor[i] >= traceUnits * molesPerUnit)
                continue;

            faded = true;
            var amount = GetAmount(i);
            amount.Vapor -= fadedUnits * molesPerUnit;
            left |= amount.Vapor >= KsFluidmos.MinVaporMoles;
            SetWithoutRecount(_keys[i], amount);
        }

        if (faded)
            RecountVapor();

        return left;
    }

    private struct SharePass(float divisor, float minimumMoles, float settledRatio, KsFluidmosPropertiesSystem? propertiesSystem)
    {
        public bool Moved;
        public KsVaporShare Result;

        public void Move(KsFluidReagentTable? first, int firstIndex, KsFluidReagentTable? second, int secondIndex, KsFluidReagentKey key)
        {
            var firstMoles = firstIndex < 0 ? 0f : first!._vapor[firstIndex];
            var secondMoles = secondIndex < 0 ? 0f : second!._vapor[secondIndex];
            var difference = firstMoles - secondMoles;
            var delta = difference / divisor;
            var starts = firstIndex < 0 && first != null || secondIndex < 0 && second != null;
            if (!(MathF.Abs(delta) >= (starts ? minimumMoles : Atmospherics.GasMinMoles)))
                return;

            Moved = true;
            // Immutable air never fills up, so what faces it drains to the last.
            var worthwhile = first == null || second == null ? Atmospherics.GasMinMoles : minimumMoles;
            if (MathF.Abs(difference) > MathF.Max(worthwhile, (firstMoles + secondMoles) * settledRatio))
                Result.Unsettled = true;

            CountHeatCapacity(key, delta);
            Add(first, firstIndex, key, -delta);
            Add(second, secondIndex, key, delta);
        }

        private static void Add(KsFluidReagentTable? table, int index, in KsFluidReagentKey key, float moles)
        {
            if (table == null)
                return;

            if (index < 0)
                table.Append(key, new KsFluidAmount(0f, 0f, moles));
            else
                table._vapor[index] += moles;
        }

        private void CountHeatCapacity(in KsFluidReagentKey key, float delta)
        {
            if (propertiesSystem == null || !propertiesSystem.TryGetProperties(key.Prototype, out var properties))
                return;

            var heatCapacity = MathF.Abs(delta) / properties.MolesPerUnit * properties.VaporHeatCapacityPerUnit;
            if (delta > 0f)
                Result.HeatCapacityToSecond += heatCapacity;
            else
                Result.HeatCapacityToFirst += heatCapacity;
        }
    }
}

/// <summary>
///     What <see cref="KsFluidReagentTable.ShareVapor"/> did.
/// </summary>
public record struct KsVaporShare
{
    /// <summary>
    ///     Whether the two are still uneven enough to share again.
    /// </summary>
    public bool Unsettled;

    /// <summary>
    ///     Unscaled heat capacity, in J/K, of the vapor that moved each way.
    /// </summary>
    public float HeatCapacityToFirst;

    /// <inheritdoc cref="HeatCapacityToFirst"/>
    public float HeatCapacityToSecond;
}
