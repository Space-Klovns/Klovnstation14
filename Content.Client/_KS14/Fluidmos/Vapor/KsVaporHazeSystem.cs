using Content.Client._KS14.Graphics;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.IoC;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.GameStates;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     Keeps the haze the server sends and blends from one update to the next. <see cref="KsVaporHazeOverlay"/> draws it.
/// </summary>
public sealed partial class KsVaporHazeSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private EntityQuery<KsVaporHazeComponent> _hazeQuery = default!;

    /// <summary>
    ///     How much of a change is left to go after one update's time. The next update picks up what is left.
    /// </summary>
    private const float LeftAfterUpdate = 0.1f;

    private float _fadeSeconds;

    /// <summary>
    ///     How much the thickest haze hides, from 0 to 1.
    /// </summary>
    public float MaximumOpacity { get; private set; }

    /// <summary>
    ///     How much denser and thinner the patches in thick haze are, as a share of it. 0 for none.
    /// </summary>
    public float Unevenness { get; private set; }

    /// <summary>
    ///     How far along the patches are on their way back to where they started, from 0 to 1. Stands still with the game.
    /// </summary>
    public float Drift { get; private set; }

    private float _driftSeconds;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeInterval, value => _fadeSeconds = Math.Clamp(KsCCVars.AtmosVaporHazeInterval.KsFiniteOrDefault(value), 0.1f, 2f), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeMaximumOpacity, value => MaximumOpacity = Math.Clamp(KsCCVars.AtmosVaporHazeMaximumOpacity.KsFiniteOrDefault(value), 0f, 0.8f), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeUnevenness, value => Unevenness = Math.Clamp(KsCCVars.AtmosVaporHazeUnevenness.KsFiniteOrDefault(value), 0f, 1f), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.AtmosVaporHazeDriftSeconds, value => _driftSeconds = MathF.Max(KsCCVars.AtmosVaporHazeDriftSeconds.KsFiniteOrDefault(value), 0f), invokeImmediately: true);
        _systemCollectionHookManager.HookAction(OnDependenciesReady);
    }

    private void OnDependenciesReady(IDependencyCollection dependencyCollection)
    {
        var overlay = new KsVaporHazeOverlay();
        dependencyCollection.InjectDependencies(overlay, oneOff: true);
        _overlayManager.AddOverlay(overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayManager.KsRemoveAndDisposeOverlay<KsVaporHazeOverlay>();
    }

    [SubscribeNetworkEvent]
    private void OnUpdate(KsVaporHazeUpdateEvent args)
    {
        foreach (var (gridNetEntity, removed) in args.Removed)
        {
            if (!TryGetEntity(gridNetEntity, out var gridUid) || !_hazeQuery.TryComp(gridUid, out var hazeComponent))
                continue;

            foreach (var index in removed)
            {
                hazeComponent.Chunks.Remove(index);
                SetTarget((gridUid.Value, hazeComponent), index);
            }
        }

        foreach (var (gridNetEntity, updated) in args.Updated)
        {
            if (!TryGetEntity(gridNetEntity, out var gridUid) || !_hazeQuery.TryComp(gridUid, out var hazeComponent))
                continue;

            foreach (var chunk in updated)
            {
                hazeComponent.Chunks[chunk.Index] = chunk;
                SetTarget((gridUid.Value, hazeComponent), chunk.Index);
            }
        }
    }

    /// <summary>
    ///     Watching a replay, which has states instead of the messages.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHandleState(Entity<KsVaporHazeComponent> entity, ref ComponentHandleState args)
    {
        var chunks = entity.Comp.Chunks;
        switch (args.Current)
        {
            case KsVaporHazeDeltaState delta:
                delta.ApplyTo(chunks);
                break;
            case KsVaporHazeState state:
                chunks.Clear();
                foreach (var (index, chunk) in state.Chunks)
                {
                    chunks[index] = chunk;
                }

                break;
            default:
                return;
        }

        foreach (var index in EnsureComp<KsVaporHazeFadeComponent>(entity.Owner).Chunks.Keys)
        {
            SetTarget(entity, index);
        }

        foreach (var index in chunks.Keys)
        {
            SetTarget(entity, index);
        }
    }

    private void SetTarget(Entity<KsVaporHazeComponent> grid, Vector2i index)
    {
        EnsureComp<KsVaporHazeFadeComponent>(grid.Owner).Chunks.GetOrNew(index).SetTarget(grid.Comp.Chunks.GetValueOrDefault(index));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_gameTiming.Paused)
            return;

        if (_driftSeconds > 0f)
            Drift = (Drift + frameTime / _driftSeconds) % 1f;

        var fraction = 1f - MathF.Pow(LeftAfterUpdate, frameTime / _fadeSeconds);
        var query = AllEntityQuery<KsVaporHazeFadeComponent>();
        while (query.MoveNext(out var fadeComponent))
        {
            foreach (var (index, fade) in fadeComponent.Chunks)
            {
                if (!fade.Done)
                    fade.Advance(fraction);

                if (fade is { Done: true, Clearing: true })
                    fadeComponent.Chunks.Remove(index);
            }
        }
    }
}
