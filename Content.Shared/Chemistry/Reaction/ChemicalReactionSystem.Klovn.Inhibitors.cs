using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;

namespace Content.Shared.Chemistry.Reaction;

public sealed partial class ChemicalReactionSystem
{
    private static bool KsIsInhibited(Solution solution, ReactionPrototype reaction)
    {
        foreach (var inhibitor in reaction.KsInhibitors)
        {
            if (solution.GetTotalPrototypeQuantity(inhibitor) > FixedPoint2.Zero)
                return true;
        }

        return false;
    }
}
