using System.Numerics;
using Content.Client.Movement.Systems;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Camera;
using Robust.Client.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodViewSystem : KsSharedFloodViewSystem
{
    /// <summary>
    /// The camera jumps instead of gliding when its view is further away than this, in tiles.
    /// </summary>
    private const float MaxGlideDistance = 2.5f;

    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<KsFloodOverseerComponent> _overseerQuery = default!;
    [Dependency] private EntityQuery<KsFloodViewComponent> _viewQuery = default!;

    // Where the local player's camera is on its way to its view, relative to the view's parent.
    private EntityUid? _glidingUid;
    private EntityUid _glideParentUid;
    private Vector2 _glidePosition;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(TransformSystem));
        UpdatesBefore.Add(typeof(ContentEyeSystem));
    }

    /// <inheritdoc/>
    protected override bool StepsView(EntityUid viewUid) => viewUid == GetLocalView();

    // A scout is its own view.
    private EntityUid? GetLocalView()
    {
        if (_playerManager.LocalEntity is not { } localUid)
            return null;

        if (_viewQuery.HasComp(localUid))
            return localUid;

        return _overseerQuery.TryComp(localUid, out var overseerComponent) && overseerComponent.Viewing
            ? overseerComponent.View
            : null;
    }

    // A view moves a whole tile at once. The camera follows it at the speed of its steps.
    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (GetLocalView() is not { } viewUid || !_viewQuery.TryComp(viewUid, out var viewComponent))
        {
            _glidingUid = null;
            return;
        }

        var transformComponent = Transform(viewUid);
        var difference = transformComponent.LocalPosition - _glidePosition;
        if (_glidingUid != viewUid || _glideParentUid != transformComponent.ParentUid ||
            difference.LengthSquared() > MaxGlideDistance * MaxGlideDistance)
        {
            _glidingUid = viewUid;
            _glideParentUid = transformComponent.ParentUid;
            _glidePosition = transformComponent.LocalPosition;
            return;
        }

        // Steps only happen on ticks, so a held key steps a little slower than the delay. Each axis is limited by
        // itself, as a diagonal step takes no longer.
        var ticks = Math.Max(1, Math.Ceiling(viewComponent.StepDelay / _gameTiming.TickPeriod - 0.001));
        var limit = new Vector2(frameTime / (float)(ticks * _gameTiming.TickPeriod.TotalSeconds));
        _glidePosition += Vector2.Clamp(difference, -limit, limit);
    }

    [SubscribeLocalEvent]
    private void OnOverseerGetEyeOffset(Entity<KsFloodOverseerComponent> entity, ref GetEyeOffsetEvent args)
        => args.Offset += GetGlideOffset(entity);

    [SubscribeLocalEvent]
    private void OnScoutGetEyeOffset(Entity<KsFloodViewComponent> entity, ref GetEyeOffsetEvent args)
        => args.Offset += GetGlideOffset(entity);

    private Vector2 GetGlideOffset(EntityUid eyeUid)
    {
        if (eyeUid != _playerManager.LocalEntity || GetLocalView() is not { } viewUid || viewUid != _glidingUid)
            return Vector2.Zero;

        var transformComponent = Transform(viewUid);
        return transformComponent.ParentUid == _glideParentUid
            ? TransformSystem.GetWorldRotation(_glideParentUid).RotateVec(_glidePosition - transformComponent.LocalPosition)
            : Vector2.Zero;
    }
}
