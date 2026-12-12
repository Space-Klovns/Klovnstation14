using Content.Client._KS14.SpriteDepth;
using Content.Shared._KS14.Lawnmower;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._KS14.Lawnmower;

/// <summary>
///     Draws a mower facing north, its seat back to the screen, under its rider; its sprite's own depth, over mobs, keeps
///         the rider down in it every other way. A contributor to <see cref="KsDrawDepthSystem"/>, which refreshes it
///         whenever it turns on the screen.
/// </summary>
public sealed partial class KsLawnmowerVisualsSystem
{
    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<KsLawnmowerComponent> entity, ref KsGetDrawDepthEvent args)
    {
        if (_drawDepthSystem.GetScreenDirection(entity) == Direction.North)
            args.LimitBelow((int)DrawDepth.Mobs - 1);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsLawnmowerComponent> entity, ref ComponentStartup args)
    {
        _drawDepthSystem.EnsureScreenFacing(entity);
        _drawDepthSystem.Refresh(entity.Owner);
    }
}
