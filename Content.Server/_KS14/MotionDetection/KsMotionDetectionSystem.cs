using Content.Shared._KS14.MotionDetection;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Trigger;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Trigger.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.MotionDetection;

public sealed partial class KsMotionDetectionSystem : EntitySystem
{
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private TriggerSystem _triggers = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan SoundInterval = TimeSpan.FromSeconds(2);
    private TimeSpan _nextRefresh;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsMotionDetectorComponent, MapInitEvent>(OnDetectorMapInit, after: [typeof(TriggerSystem)]);
        SubscribeLocalEvent<KsMotionDetectorComponent, AnchorStateChangedEvent>(OnDetectorAnchored, after: [typeof(TriggerSystem), typeof(CollideOnAnchorSystem)]);
        SubscribeLocalEvent<KsMotionDetectorComponent, TriggerEvent>(OnDetected);
        Subs.BuiEvents<KsMotionConsoleComponent>(KsMotionDetectionUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<KsMotionDetectorToggleMessage>(OnToggle);
        });
    }

    private void OnDetectorMapInit(Entity<KsMotionDetectorComponent> ent, ref MapInitEvent args)
    {
        _triggers.Trigger(ent, key: ent.Comp.Enabled ? "enable" : "disable", predicted: false);
    }

    private void OnDetectorAnchored(Entity<KsMotionDetectorComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored && HasComp<ActiveTimerTriggerComponent>(ent))
            _triggers.StopTimerTrigger(ent.Owner);
        _triggers.Trigger(ent, key: args.Anchored && ent.Comp.Enabled ? "enable" : "disable", predicted: false);
    }

    private void OnDetected(Entity<KsMotionDetectorComponent> ent, ref TriggerEvent args)
    {
        if (args.Key == "enable")
            ent.Comp.Enabled = true;
        else if (args.Key == "disable")
        {
            ent.Comp.Enabled = false;
            ent.Comp.DetectedUntil = TimeSpan.Zero;
        }
        else if (args.Key == "toggle")
        {
            ent.Comp.Enabled = !ent.Comp.Enabled;
            if (!ent.Comp.Enabled)
                ent.Comp.DetectedUntil = TimeSpan.Zero;
        }

        if (args.Key != "sensor" || args.User == null || !TryComp<TriggerOnProximityComponent>(ent, out var detector)
            || !detector.Enabled || Transform(ent).GridUid is not { } grid)
            return;

        ent.Comp.DetectedUntil = _timing.CurTime + detector.Cooldown;
        var consoles = EntityQueryEnumerator<KsMotionConsoleComponent, TransformComponent>();
        while (consoles.MoveNext(out var uid, out var console, out var transform))
        {
            if (transform.GridUid != grid || !transform.Anchored || !_power.IsPowered(uid)
                || !_ui.IsUiOpen(uid, KsMotionDetectionUiKey.Key) || console.NextSound > _timing.CurTime)
                continue;

            console.NextSound = _timing.CurTime + SoundInterval;
            _ui.ServerSendUiMessage(uid, KsMotionDetectionUiKey.Key, new KsMotionDetectionSoundMessage(console.DetectionSound));
        }
    }

    private void OnOpened(Entity<KsMotionConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        _ui.SetUiState(ent.Owner, KsMotionDetectionUiKey.Key, GetState(Transform(ent).GridUid));
    }

    private void OnToggle(Entity<KsMotionConsoleComponent> ent, ref KsMotionDetectorToggleMessage args)
    {
        var transform = Transform(ent);
        if (transform.Anchored && _power.IsPowered(ent.Owner) && transform.GridUid is { } grid
            && TryGetEntity(args.Target, out var target) && HasComp<KsMotionDetectorComponent>(target)
            && Transform(target.Value) is { Anchored: true } detectorTransform && detectorTransform.GridUid == grid)
        {
            if (HasComp<ActiveTimerTriggerComponent>(target))
                _triggers.StopTimerTrigger(target.Value);
            _triggers.Trigger(target.Value, key: args.Enabled ? "enable" : "disable", predicted: false);
        }

        _ui.SetUiState(ent.Owner, KsMotionDetectionUiKey.Key, GetState(transform.GridUid));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextRefresh)
            return;

        _nextRefresh = _timing.CurTime + RefreshInterval;
        var states = new Dictionary<EntityUid, KsMotionDetectionUiState>();
        var consoles = EntityQueryEnumerator<KsMotionConsoleComponent, TransformComponent>();
        while (consoles.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.GridUid is not { } grid || !_ui.IsUiOpen(uid, KsMotionDetectionUiKey.Key))
                continue;

            if (!states.TryGetValue(grid, out var state))
            {
                state = GetState(grid);
                states.Add(grid, state);
            }
            _ui.SetUiState(uid, KsMotionDetectionUiKey.Key, state);
        }
    }

    private KsMotionDetectionUiState GetState(EntityUid? grid)
    {
        var markers = new List<KsMotionDetectorMarker>();
        var detectors = EntityQueryEnumerator<KsMotionDetectorComponent, TriggerOnProximityComponent, TransformComponent>();
        while (detectors.MoveNext(out var uid, out var motionDetector, out var detector, out var transform))
        {
            if (!transform.Anchored || grid == null || transform.GridUid != grid)
                continue;

            markers.Add(new KsMotionDetectorMarker(GetNetEntity(uid), transform.LocalPosition, detector.Enabled,
                detector.Enabled && motionDetector.DetectedUntil > _timing.CurTime));
        }
        return new KsMotionDetectionUiState(markers);
    }
}
