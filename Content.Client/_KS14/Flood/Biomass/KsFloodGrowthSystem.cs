using System.Numerics;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Client.GameObjects;
using Robust.Client.Player;

namespace Content.Client._KS14.Flood.Biomass;

/// <summary>
/// Shows the Flood and ghosts how close a growth is to its next carrier: it swells and pulses faster as the carrier
/// nears, and goes dull while release is paused. Everyone else sees it unchanged.
/// </summary>
public sealed partial class KsFloodGrowthSystem : KsSharedFloodGrowthSystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private EntityQuery<KsFloodGrowthVisualsComponent> _visualsQuery = default!;

    // Multiples of the sprite's own scale, just after a carrier and as the next one is due.
    private const float SmallestScale = 0.8f;
    private const float LargestScale = 1.15f;

    private const float PulseDepth = 0.04f;
    private const float PulsesPerSecond = 0.4f;
    private const float WarningPulsesPerSecond = 2f;

    private static readonly Color PausedColor = new(0.55f, 0.55f, 0.55f);

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var canSee = _playerManager.LocalEntity is { } viewerUid && FormSystem.CanSeeHiveInfo(viewerUid);
        var now = GameTiming.CurTime + GameTiming.TickRemainder;
        var query = EntityQueryEnumerator<KsFloodGrowthComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var growthComponent, out var spriteComponent))
        {
            // A predicted placement has no server deadline yet.
            if (!canSee || growthComponent.NextSpawn == TimeSpan.Zero)
            {
                if (_visualsQuery.TryComp(uid, out var oldComponent))
                {
                    Apply((uid, spriteComponent), oldComponent.Scale, oldComponent.Color);
                    RemCompDeferred<KsFloodGrowthVisualsComponent>(uid);
                }

                continue;
            }

            if (!_visualsQuery.TryComp(uid, out var visualsComponent) ||
                visualsComponent.LifeStage > ComponentLifeStage.Running)
            {
                visualsComponent = EnsureComp<KsFloodGrowthVisualsComponent>(uid);
                visualsComponent.Scale = spriteComponent.Scale;
                visualsComponent.Color = spriteComponent.Color;
            }

            if (growthComponent.Hold != KsFloodSpawnHold.None)
            {
                Apply((uid, spriteComponent), visualsComponent.Scale, visualsComponent.Color * PausedColor);
                continue;
            }

            var swell = GetSwell((uid, growthComponent), now);
            Apply((uid, spriteComponent), visualsComponent.Scale * swell, visualsComponent.Color);
        }
    }

    private static float GetSwell(Entity<KsFloodGrowthComponent> entity, TimeSpan now)
    {
        var interval = (float)entity.Comp.SpawnInterval.TotalSeconds;
        var warning = (float)entity.Comp.WarningTime.TotalSeconds;
        var remaining = Math.Max(0f, (float)(entity.Comp.NextSpawn - now).TotalSeconds);
        var progress = interval > 0 ? Math.Clamp(1f - remaining / interval, 0f, 1f) : 1f;

        // Counted from the deadline, and continuous where the faster pulse of the warning takes over.
        var cycles = remaining > warning
            ? -remaining * PulsesPerSecond
            : -warning * PulsesPerSecond + (warning - remaining) * WarningPulsesPerSecond;

        return MathHelper.Lerp(SmallestScale, LargestScale, progress) + PulseDepth * MathF.Sin(cycles * MathF.Tau);
    }

    private void Apply(Entity<SpriteComponent> entity, Vector2 scale, Color color)
    {
        _spriteSystem.SetScale(entity.AsNullable(), scale);
        _spriteSystem.SetColor(entity.AsNullable(), color);
    }
}
