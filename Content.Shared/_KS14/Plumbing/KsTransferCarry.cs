using Content.Shared.FixedPoint;

namespace Content.Shared._KS14.Plumbing;

/// <summary>
///     Lets a device move reagents at a steady rate in steps that a solution can hold, which are whole hundredths of a unit.
/// </summary>
public static class KsTransferCarry
{
    /// <summary>
    ///     Returns how much of <paramref name="amount"/> to move now, and keeps the rest for the next time.
    /// </summary>
    /// <param name="carry">What rounding left over so far. Can be slightly negative, when it rounded up.</param>
    public static FixedPoint2 Take(float amount, ref float carry)
    {
        var wanted = amount + carry;
        var taken = FixedPoint2.New(wanted);
        // Cast first: without it the subtraction rounds the wanted amount to hundredths too, and nothing is left.
        carry = wanted - (float)taken;

        return taken;
    }
}
