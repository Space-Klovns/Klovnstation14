using System.Numerics;
using Content.Shared.Sprite;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Squish;

/// <summary>
///     Generalized TG-style squishing: scale an entity down/wide (or tall/narrow), then restore it after a duration.
///         Repeated squishes in the same orientation stack up to a caller-given maximum.
/// </summary>
public sealed partial class KsSquishSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedScaleVisualsSystem _scaleVisuals = default!;

    private const float Short = 5f / 7f;
    private const float Tall = 7f / 5f;

    [SubscribeLocalEvent]
    private void OnSquishedShutdown(Entity<KsSquishedComponent> squished, ref ComponentShutdown args)
    {
        if (_gameTiming.ApplyingState || TerminatingOrDeleted(squished.Owner))
            return;

        _scaleVisuals.SetSpriteScale(squished.Owner, squished.Comp.OriginalScale);
    }

    /// <summary>
    ///     Squishes <paramref name="target"/> for <paramref name="duration"/>; vertical by default, horizontal inverted.
    ///         Calling again while still squished in the same orientation raises <see cref="KsSquishedComponent.Level"/>
    ///         by one, up to <paramref name="maxLevel"/>, and refreshes the duration.
    /// </summary>
    public bool TrySquish(EntityUid target, TimeSpan duration, bool horizontal = false, int maxLevel = 1)
    {
        if (duration <= TimeSpan.Zero || maxLevel < 1 || TerminatingOrDeleted(target))
            return false;

        var existing = TryComp<KsSquishedComponent>(target, out var squished) ? squished : null;
        if (existing != null && existing.LifeStage > ComponentLifeStage.Running)
            existing = null;

        var originalScale = existing?.OriginalScale ?? _scaleVisuals.GetSpriteScale(target);
        var level = 1;
        if (existing != null && existing.Horizontal == horizontal)
            level = Math.Min(existing.Level + 1, maxLevel);

        squished = EnsureComp<KsSquishedComponent>(target);
        squished.OriginalScale = originalScale;
        squished.Horizontal = horizontal;
        squished.Level = level;
        squished.EndTime = _gameTiming.CurTime + duration;
        Dirty(target, squished);

        var horizontalFactor = horizontal ? MathF.Pow(Short, level) : MathF.Pow(Tall, level);
        var verticalFactor = horizontal ? MathF.Pow(Tall, level) : MathF.Pow(Short, level);
        _scaleVisuals.SetSpriteScale(target, new Vector2(originalScale.X * horizontalFactor, originalScale.Y * verticalFactor));
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<KsSquishedComponent>();
        while (query.MoveNext(out var uid, out var squished))
        {
            if (squished.LifeStage > ComponentLifeStage.Running || _gameTiming.CurTime < squished.EndTime)
                continue;

            // Shutdown restores the original scale.
            RemCompDeferred(uid, squished);
        }
    }
}
