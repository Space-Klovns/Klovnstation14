using Content.Server._KS14.Sensors.Consoles;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     Answers sensor sweeps for <see cref="KsElintComponent"/>. ELINT is a passive
///         listener: it emits nothing and detects no grids by their own signature. It
///         reads the active-emission registry
///         (<see cref="KsEmissionSystem.RadarEmissions"/> / JammerEmissions) and, for each
///         emitter cone it sits inside, produces a contact of the emitting grid: an
///         orange radar return, or a magenta jammer return. The detection carries the
///         emitter's true position (the pool needs the truth for dedup, ghost pruning
///         and triangulation), but the shipped array resolves only a BEARING
///         (<c>resolvesPosition: Bearing</c> in YAML), so consoles get a direction
///         strobe, not a fix, until datalink triangulation (or completed focus
///         analysis) earns one. It also carries the heard emission's band, pattern and
///         relative signal strength as identification intel.
///     Detection reach scales with <see cref="KsElintComponent.IgnoreFraction"/>: a
///         sensitive ELINT hears an emitter across nearly its whole cone (for a radar,
///         out to ~twice its detection range), a crude one only once close. ELINT is
///         deaf entirely while its own grid runs any active emitter (radar or jammer).
///     It subclasses <see cref="KsEmissionListenerSystem"/> for the shared listener
///         shape and, through it, the occluder line of sight run FROM the emitter: a
///         radar beam is blocked by terrain, so an ELINT in a radar's shadow is deaf to
///         it. Jamming ignores line of sight, so the jammer test does not.
/// </summary>
public sealed partial class KsElintSystem : KsEmissionListenerSystem
{
    [Dependency] private KsSensorSystem _sensors = default!;
    [Dependency] private KsSensorConsoleSystem _consoles = default!;
    [Dependency] private KsSensorIntelSystem _intel = default!;

    /// <summary>
    ///     Points every ELINT array on the grid at one designated emitter for focus
    ///         analysis (null clears): one focused emitter per grid, mirroring the
    ///         grid-wide radar/jammer toggles. Retargeting resets progress.
    /// </summary>
    public void SetGridFocus(EntityUid grid, EntityUid? target)
    {
        var query = EntityQueryEnumerator<KsElintComponent, TransformComponent>();
        while (query.MoveNext(out _, out var elint, out var xform))
        {
            if (xform.GridUid != grid || elint.FocusTarget == target)
                continue;

            elint.FocusTarget = target;
            elint.FocusProgress = 0f;
        }

        // Focus state lives on the sensor components, not in any contact pool, so
        // the change-gated console push must be forced for the FOCUSED flag to move.
        _consoles.ForceConsolePush(grid);
    }

    [SubscribeLocalEvent]
    private void OnSweep(Entity<KsElintComponent> ent, ref KsSensorSweepEvent args)
    {
        // Self-blind: any active emitter (radar OR jammer) on our own grid drowns the ELINT.
        if (!TryGetListener(args.Sensor, out var listener) || Emissions.IsGridEmitting(listener.Grid))
            return;

        var sensitivity = 1f - Math.Clamp(ent.Comp.IgnoreFraction, 0f, 0.99f);
        var focusHeard = false;

        foreach (var radar in Emissions.RadarEmissions)
        {
            if (!Hears(listener, radar, sensitivity))
                continue;

            focusHeard |= radar.Grid == ent.Comp.FocusTarget;
            args.Detections.Add(BuildDetection(listener, radar, EvaluateRange(args.Sensor, radar)));
        }

        foreach (var jammer in Emissions.JammerEmissions)
        {
            if (!Hears(listener, jammer, sensitivity))
                continue;

            focusHeard |= jammer.Grid == ent.Comp.FocusTarget;
            args.Detections.Add(BuildDetection(listener, jammer));
        }

        if (focusHeard)
            AnalyseFocus(ent, args.Detections);
    }

    /// <summary>
    ///     The emitter's own detection range measures the emitting sensor rather than
    ///         the target grid, so the grid-metric evaluator cannot produce it; it still
    ///         goes through the prototype's formatting and the sensor's declared intel list.
    /// </summary>
    private Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? EvaluateRange(KsSensorComponent sensor, KsRadarEmission radar)
    {
        return _intel.EvaluateDeclaredMetric(sensor.Intel, KsSensorMetric.EmitterRange, radar.MaxRange) is { } readout
            ? new Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout> { [readout.Id] = readout.Value }
            : null;
    }

    /// <summary>
    ///     One tick of focus analysis on the designated emitter this array heard this
    ///         sweep: progress advances one sweep's worth, every unlocked stage's
    ///         intel is evaluated against the target grid and folded into the
    ///         detections (sticky, so it survives track loss), and at 100% the
    ///         detections upgrade to an Exact fix for as long as the track is maintained.
    /// </summary>
    private void AnalyseFocus(Entity<KsElintComponent> ent, List<KsSensorDetection> detections)
    {
        if (ent.Comp.FocusTarget is not { } focus)
            return;

        AdvanceFocus(ent);

        var stageIntel = EvaluateUnlockedStages(ent.Comp, focus);
        var exact = ent.Comp.FocusProgress >= 1f;

        for (var i = 0; i < detections.Count; i++)
        {
            var detection = detections[i];
            if (detection.TargetGrid != focus)
                continue;

            detections[i] = detection with
            {
                Intel = MergeIntel(detection.Intel, stageIntel),
                QualityOverride = exact ? KsPositionQuality.Exact : detection.QualityOverride,
            };
        }
    }

    private void AdvanceFocus(Entity<KsElintComponent> ent)
    {
        var step = (float)(_sensors.UpdateInterval.TotalSeconds / Math.Max(1d, ent.Comp.AnalysisTime.TotalSeconds));
        var advanced = Math.Min(1f, ent.Comp.FocusProgress + step);

        // Only while it actually moves: a completed analysis held on a live track
        // would otherwise re-push every console every tick forever.
        if (advanced == ent.Comp.FocusProgress)
            return;

        ent.Comp.FocusProgress = advanced;

        // Progress lives on this component, not in any contact pool, so the
        // change-gated console push must be forced for the ANALYSIS % to count up.
        _consoles.ForceConsolePush(Transform(ent).GridUid);
    }

    private Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? EvaluateUnlockedStages(KsElintComponent component, EntityUid focus)
    {
        if (!PhysicsQuery.TryGetComponent(focus, out var physics) || !GridQuery.TryGetComponent(focus, out var grid))
            return null;

        List<ProtoId<KsSensorIntelPrototype>>? unlocked = null;
        foreach (var stage in component.AnalysisStages)
        {
            if (component.FocusProgress < stage.Progress)
                continue;

            unlocked ??= new List<ProtoId<KsSensorIntelPrototype>>();
            unlocked.AddRange(stage.Unlocks);
        }

        return unlocked == null ? null : _intel.Evaluate(unlocked, focus, physics, grid);
    }

    /// <summary>
    ///     Into a copy: source records treat detection intel as immutable.
    /// </summary>
    private static Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? MergeIntel(
        Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? intel,
        Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? added)
    {
        if (intel == null || added == null)
            return intel ?? added;

        var merged = new Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>(intel);
        foreach (var (key, value) in added)
            merged[key] = value;

        return merged;
    }
}
