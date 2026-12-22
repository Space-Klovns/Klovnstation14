using Content.Shared.Buckle.Components;
using Robust.Shared.Audio;

namespace Content.Shared.Buckle;

public abstract partial class SharedBuckleSystem
{
    /// <summary>
    /// Changes the sound a strap makes when something is buckled to it, for a caller that plays its own.
    /// </summary>
    /// <returns>The sound it made before, to put back.</returns>
    public SoundSpecifier? KsSwapBuckleSound(Entity<StrapComponent> strap, SoundSpecifier? sound)
    {
        var previous = strap.Comp.BuckleSound;
        strap.Comp.BuckleSound = sound;
        return previous;
    }
}
