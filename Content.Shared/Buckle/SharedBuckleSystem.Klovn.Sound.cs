using Content.Shared.Buckle.Components;

namespace Content.Shared.Buckle;

public abstract partial class SharedBuckleSystem
{
    /// <summary>
    /// Stops a strap from making a sound when something is buckled to it, for a caller that plays its own.
    /// </summary>
    public void KsSilenceBuckling(Entity<StrapComponent> strap)
        => strap.Comp.BuckleSound = null;
}
