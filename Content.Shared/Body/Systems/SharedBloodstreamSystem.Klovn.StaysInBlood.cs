using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;

namespace Content.Shared.Body.Systems;

// Reagents with ReagentPrototype.KsStaysInBlood are never bled out; the rest of what bleeds out still goes.
public abstract partial class SharedBloodstreamSystem
{
    /// <summary>
    ///     Puts back into the blood any reagent that bleeding must not take out of it.
    /// </summary>
    private void KsKeepStayingReagents(Entity<SolutionComponent> blood, Solution leaked)
    {
        foreach (var quantity in leaked.Contents.ToArray())
        {
            if (!ProtoMan.TryIndex<ReagentPrototype>(quantity.Reagent.Prototype, out var reagent) || !reagent.KsStaysInBlood)
                continue;

            var kept = leaked.RemoveReagent(quantity);
            SolutionContainer.TryAddReagent(blood, quantity.Reagent, kept, out _);
        }
    }
}
