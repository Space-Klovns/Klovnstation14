using System.Numerics;
using Content.Shared.Gravity;
using Robust.Client.GameObjects;
using Robust.Shared.GameStates;

namespace Content.Client.Gravity;

// Upstream's float animation only stops by running out, so a mob kept bobbing for up to 4 s after gravity returned.
public sealed partial class FloatingVisualizerSystem
{
    [Dependency] private SpriteSystem _spriteSystem = default!;

    // The client never receives WeightlessnessChangedEvent, only the networked CanFloat.
    [SubscribeLocalEvent]
    private void KsOnFloatingVisualsAfterAutoHandleState(Entity<FloatingVisualsComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        if (entity.Comp.CanFloat)
            return;

        AnimationSystem.Stop(entity.Owner, entity.Comp.AnimationKey);

        // The keyframes start and end at zero, so zero is the offset the sprite had before the animation.
        if (TryComp<SpriteComponent>(entity, out var spriteComponent))
            _spriteSystem.SetOffset((entity.Owner, spriteComponent), Vector2.Zero);
    }
}
