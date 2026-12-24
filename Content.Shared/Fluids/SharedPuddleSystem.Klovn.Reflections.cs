using Content.Shared.Chemistry.Components;
using Content.Shared.Fluids.Components;

namespace Content.Shared.Fluids;

public abstract partial class SharedPuddleSystem
{
    /// <summary>
    ///     What is in a puddle has changed. Unlike the rest of <see cref="OnSolutionUpdate"/>, also called on the client
    ///         while it applies the server's state, so only for what isn't networked.
    /// </summary>
    protected virtual void KsOnPuddleSolutionChanged(Entity<PuddleComponent> entity, Solution solution)
    {
    }

    /// <summary>
    ///     How strongly a puddle of a solution reflects: the mean of its reagents, by volume.
    /// </summary>
    public float KsGetReflectivity(Solution solution)
    {
        var total = 0f;
        var volume = 0f;
        foreach (var (reagentId, quantity) in solution.Contents)
        {
            if (!ProtoMan.TryIndex<Content.Shared.Chemistry.Reagent.ReagentPrototype>(reagentId.Prototype, out var reagentPrototype))
                continue;

            total += (float)quantity * reagentPrototype.KsReflectivity;
            volume += (float)quantity;
        }

        return volume > 0f ? Math.Clamp(total / volume, 0f, 1f) : 0f;
    }
}
