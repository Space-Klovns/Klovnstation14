using Content.Shared._KS14.WallHealer;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client._KS14.WallHealer;

/// <summary>
///     Shows how full each of a wall healer's pools is, on the sprite layer the pool names. A recharge is worked out
///         when read, so nothing announces it; recharging stations are looked at again every so often.
/// </summary>
public sealed partial class KsWallHealerVisualizerSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private KsWallHealerSystem _wallHealerSystem = default!;

    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    /// <summary>
    ///     How often recharging stations' bars are brought up to date. A bar step takes far longer to fill.
    /// </summary>
    private static readonly TimeSpan RechargeRefreshInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextRechargeRefresh;

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsWallHealerComponent> healer, ref ComponentStartup args)
    {
        if (_spriteQuery.TryComp(healer, out var spriteComponent))
        {
            Entity<SpriteComponent?> sprite = (healer.Owner, spriteComponent);
            if (healer.Comp.CasingState is { } casingState)
                SetLayerState(sprite, KsWallHealerVisualLayers.Casing, casingState);

            if (healer.Comp.CasingLightsState is { } lightsState)
            {
                SetLayerState(sprite, KsWallHealerVisualLayers.CasingLights, lightsState);
                SetLayerState(sprite, KsWallHealerVisualLayers.CasingLightsUnshaded, lightsState);
            }
        }

        UpdatePoolLayers(healer);
    }

    /// <summary>
    ///     Shows the layer mapped to <paramref name="key"/> with <paramref name="state"/>, if the sprite has it.
    /// </summary>
    private void SetLayerState(Entity<SpriteComponent?> sprite, KsWallHealerVisualLayers key, string state)
    {
        if (!_spriteSystem.LayerMapTryGet(sprite, key, out var layer, false))
            return;

        _spriteSystem.LayerSetRsiState(sprite, layer, state);
        _spriteSystem.LayerSetVisible(sprite, layer, true);
    }

    [SubscribeLocalEvent]
    private void OnAfterHandleState(Entity<KsWallHealerComponent> healer, ref AfterAutoHandleStateEvent args)
    {
        UpdatePoolLayers(healer);
    }

    [SubscribeLocalEvent]
    private void OnPoolsChanged(Entity<KsWallHealerComponent> healer, ref KsWallHealerPoolsChangedEvent args)
    {
        UpdatePoolLayers(healer);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_gameTiming.RealTime < _nextRechargeRefresh)
            return;

        _nextRechargeRefresh = _gameTiming.RealTime + RechargeRefreshInterval;

        var query = EntityQueryEnumerator<KsWallHealerComponent>();
        while (query.MoveNext(out var uid, out var healerComponent))
        {
            if (healerComponent.RechargeStart != null)
                UpdatePoolLayers((uid, healerComponent));
        }
    }

    private void UpdatePoolLayers(Entity<KsWallHealerComponent> healer)
    {
        if (!_spriteQuery.TryComp(healer, out var spriteComponent))
            return;

        var fillSteps = Math.Max(healer.Comp.FillSteps, 1);
        for (var i = 0; i < healer.Comp.Pools.Count; i++)
        {
            if (healer.Comp.Pools[i].Layer is not { } layerKey
                || !_spriteSystem.LayerMapTryGet((healer.Owner, spriteComponent), layerKey, out var layerIndex, false))
                continue;

            // State 0 is full and the last is empty.
            var step = fillSteps - (int)MathF.Round(fillSteps * _wallHealerSystem.GetPoolFill(healer, i));
            _spriteSystem.LayerSetRsiState((healer.Owner, spriteComponent), layerIndex, $"{healer.Comp.FillStatePrefix}{step}");
        }
    }
}
