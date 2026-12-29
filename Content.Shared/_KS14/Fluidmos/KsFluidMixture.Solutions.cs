using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;

namespace Content.Shared._KS14.Fluidmos;

/// <content>
///     Moving reagents between a mixture and a <see cref="Solution"/>.
/// </content>
public sealed partial class KsFluidMixture
{
    /// <summary>
    ///     Adds a solution's reagents as liquid. The caller merges the temperature.
    /// </summary>
    public void AddSolution(Solution solution)
    {
        var written = false;
        foreach (var reagentQuantity in solution.Contents)
        {
            written |= AddLiquidWithoutRecount(KsFluidReagentKey.From(reagentQuantity.Reagent), (float)reagentQuantity.Quantity);
        }

        if (written)
            Reagents.Recount();
    }

    /// <summary>
    ///     Adds a solution's reagents as unlinked vapor, undoing <see cref="TakeVaporAsSolution"/>. The caller merges the
    ///         temperature.
    /// </summary>
    public void AddSolutionAsVapor(Solution solution, KsFluidmosPropertiesSystem propertiesSystem)
    {
        foreach (var (reagent, quantity) in solution.Contents)
        {
            var key = KsFluidReagentKey.From(reagent);
            Reagents.TryGetAmount(key, out var amount);
            amount.Vapor += (float)quantity * propertiesSystem.GetMolesPerUnit(key.Prototype);
            Reagents.SetWithoutRecount(key, amount);
        }

        if (solution.Contents.Count > 0)
            Reagents.Recount();
    }

    /// <summary>
    ///     Units the unlinked vapor came from.
    /// </summary>
    public float GetVaporUnits(KsFluidmosPropertiesSystem propertiesSystem)
    {
        var units = 0f;
        for (var i = 0; i < Reagents.Count; i++)
        {
            var vapor = Reagents.GetAmount(i).Vapor;
            if (vapor > 0f)
                units += vapor / propertiesSystem.GetMolesPerUnit(Reagents.GetKey(i).Prototype);
        }

        return units;
    }

    /// <summary>
    ///     Takes up to <paramref name="units"/> of liquid, spread across the reagents in proportion, as a solution. What
    ///         <see cref="FixedPoint2"/> truncates stays in the mixture. The caller sets the temperature.
    /// </summary>
    public Solution TakeLiquidAsSolution(float units)
    {
        var liquidUnits = LiquidUnits;
        if (units <= 0f || liquidUnits <= 0f)
            return new Solution();

        return TakeAsSolution(SolutionPhase.Liquid, MathF.Min(units / liquidUnits, 1f));
    }

    /// <summary>
    ///     Takes all the solid as a solution. The caller sets the temperature.
    /// </summary>
    public Solution TakeSolidAsSolution()
    {
        return TakeAsSolution(SolutionPhase.Solid, 1f);
    }

    /// <summary>
    ///     Takes up to <paramref name="moles"/> of unlinked vapor, in proportion, as a solution of the units it came from.
    /// </summary>
    public Solution TakeVaporAsSolution(float moles, KsFluidmosPropertiesSystem propertiesSystem)
    {
        var vaporMoles = VaporMoles;
        if (moles <= 0f || vaporMoles <= 0f)
            return new Solution();

        return TakeAsSolution(SolutionPhase.Vapor, MathF.Min(moles / vaporMoles, 1f), propertiesSystem);
    }

    /// <summary>
    ///     All the unlinked vapor, in proportion, as a solution of the units it came from, without changing the mixture.
    ///         "Get" does not mutate, unlike <see cref="TakeVaporAsSolution"/>.
    /// </summary>
    public Solution GetVaporAsSolution(KsFluidmosPropertiesSystem propertiesSystem)
    {
        var solution = new Solution();
        if (VaporMoles <= 0f)
            return solution;

        // Backwards, so the solution lists reagents in the order taking them would.
        for (var i = Reagents.Count - 1; i >= 0; i--)
        {
            var key = Reagents.GetKey(i);
            var vapor = Reagents.GetAmount(i).Vapor;
            if (vapor <= 0f)
                continue;

            var quantity = FixedPoint2.New(vapor / propertiesSystem.GetMolesPerUnit(key.Prototype));
            if (quantity > FixedPoint2.Zero)
                solution.AddReagent(key.ToReagentId(), quantity);
        }

        return solution;
    }

    /// <summary>
    ///     Takes <paramref name="ratio"/> of every reagent's <paramref name="phase"/> as a solution, in units.
    /// </summary>
    /// <param name="propertiesSystem">What turns vapor's moles into units; needed for vapor only.</param>
    private Solution TakeAsSolution(SolutionPhase phase, float ratio, KsFluidmosPropertiesSystem? propertiesSystem = null)
    {
        var solution = new Solution();
        for (var i = Reagents.Count - 1; i >= 0; i--)
        {
            var key = Reagents.GetKey(i);
            var amount = Reagents.GetAmount(i);
            var held = phase switch
            {
                SolutionPhase.Solid => amount.Solid,
                SolutionPhase.Liquid => amount.Liquid,
                _ => amount.Vapor,
            };
            if (held <= 0f)
                continue;

            // Solid and liquid are kept in units already.
            var perUnit = phase == SolutionPhase.Vapor ? propertiesSystem!.GetMolesPerUnit(key.Prototype) : 1f;
            var quantity = FixedPoint2.New(held * ratio / perUnit);
            if (quantity <= FixedPoint2.Zero)
                continue;

            solution.AddReagent(key.ToReagentId(), quantity);
            var remainder = KsFluidAmount.Remainder(held, (float)quantity * perUnit);
            switch (phase)
            {
                case SolutionPhase.Solid:
                    amount.Solid = remainder;
                    break;
                case SolutionPhase.Liquid:
                    amount.Liquid = remainder;
                    break;
                default:
                    amount.Vapor = remainder;
                    break;
            }

            Reagents.SetWithoutRecount(key, amount, keepTraces: true);
        }

        // Every quantity taken was written back, so an empty solution means an untouched table.
        if (solution.Contents.Count > 0)
            Reagents.Recount();

        return solution;
    }

    private enum SolutionPhase : byte
    {
        Solid,
        Liquid,
        Vapor,
    }
}
