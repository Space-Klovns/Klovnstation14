using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.Sensors;
using Robust.Shared.Map;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     Answers sensor sweeps and coverage requests for <see cref="KsRadarComponent"/>.
///         Active radar works like IRST (the same Model B curve, the same occluder-gated
///         line of sight WITH bleed-through) but keyed on a grid's radar cross-section
///         (<see cref="KsSensorIntelSystem.GetRadarSignature"/>) instead of its heat, and
///         as an ACTIVE sensor:
///     <list type="bullet">
///         <item>Its coverage cone reaches <see cref="KsRadarComponent.ConeRangeFactor"/>
///             times MaxRange, past the range it can resolve; the outer band is where
///             enemy ELINT hears it first (the cone carries <c>Emitting</c>).</item>
///         <item>A grid this set cannot perceive at all (see <see cref="KsSignatureCurve.GetPerceptionFloor"/>)
///             casts no radar shadow, so the detection ray passes through it and a bright
///             ship behind a stealthy one is still seen. RCS governs only a target's own
///             return strength, never whether it is cover. The sensor's own hull always blocks.</item>
///     </list>
///     Radar does NOT answer <see cref="KsSensorPointVisibleEvent"/>: a stealthy
///         (sub-<see cref="KsRadarComponent.MinDetectable"/>) ship on a ghost's last spot is
///         invisible to it, so a clear view there proves nothing. Radar ghosts persist until
///         a sighting revives them, a visual sensor confirms the spot empty, or the grid dies.
/// </summary>
public sealed partial class KsRadarSystem : KsSignatureSensorSystem
{
    [Dependency] private KsSensorIntelSystem _intel = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;

    protected override float GetSignature(EntityUid gridUid)
    {
        return _intel.GetRadarSignature(gridUid);
    }

    private static KsSignatureCurve GetCurve(KsRadarComponent component)
    {
        return new KsSignatureCurve(component.MinDetectable, component.MinDetectableAtMaxRange, component.Factor);
    }

    [SubscribeLocalEvent]
    private void OnSweep(Entity<KsRadarComponent> ent, ref KsSensorSweepEvent args)
    {
        // A jammed radar's returns are suppressed: it produces no normal contacts.
        // On the tick it becomes jammed a homing set emits one return revealing the
        // jammer (magenta), then goes dark. Radar-exclusive tracks it was feeding
        // decay to ghosts via the normal expiry; anything IRST/visual/datalink also
        // holds stays live on those sources.
        // Checked before any sweep work: jamming is resolved at
        // the top of the tick, so the broadphase, the RCS crawl and a fan of occluder
        // raycasts would be paid for only to discard the results.
        if (_emissions.IsRadarJammed(args.Sensor))
        {
            if (ent.Comp.HomeOnJam && _emissions.TryGetNewlyJammed(args.Sensor, out var jam))
                args.Detections.Add(_emissions.BuildHomeOnJamDetection(jam));
            return;
        }

        var sensorXform = Transform(args.Sensor);
        if (sensorXform.MapID != MapId.Nullspace)
            SweepSignatures(ref args, sensorXform, GetCurve(ent.Comp));
    }

    /// <summary>
    ///     The emitting cone, reaching <see cref="KsRadarComponent.ConeRangeFactor"/> times
    ///         MaxRange. The band past MaxRange is
    ///         illuminated-but-not-resolved, where enemy ELINT hears it first.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCoverage(Entity<KsRadarComponent> ent, ref KsSensorCoverageEvent args)
    {
        args.WorldPoints = ComputeSignatureCoverage(args.Sensor, GetCurve(ent.Comp), args.Sensor.Comp.MaxRange * ent.Comp.ConeRangeFactor);

        // An operational radar is always emitting (on == emitting): the cone files
        // as an active emitter so it pulses as a "you are lit up" tell.
        args.Emitting = args.WorldPoints != null;
    }
}
