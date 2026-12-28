using Content.Shared._KS14.Sensors;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     Answers sensor sweeps for <see cref="KsRwrComponent"/>. The RWR is the
///         defensive tripwire below the ELINT array: it hears only emissions that
///         actually ILLUMINATE its own grid (a foreign radar cone with line of
///         sight onto the hull, a foreign jam slice covering the centre of mass)
///         and files each as a bare bearing of the emitting grid, with the heard
///         band/pattern/strength as identification intel. No sensitivity tuning,
///         no focus analysis, and deliberately NO self-blind: a warning receiver
///         must keep warning while the own radar is up, and it never reports the
///         own grid's emissions in the first place.
///     Because a radar's cone reaches ~twice its detection range, the RWR warns
///         the crew while the painting radar still cannot resolve them. The
///         detections ride the pool and datalink like any other, so an ally's RWR
///         pings the whole fleet.
/// </summary>
public sealed partial class KsRwrSystem : KsEmissionListenerSystem
{
    [SubscribeLocalEvent]
    private void OnSweep(Entity<KsRwrComponent> ent, ref KsSensorSweepEvent args)
    {
        if (!TryGetListener(args.Sensor, out var listener))
            return;

        // Heard exactly when they illuminate us, so out to the full reach.
        foreach (var radar in Emissions.RadarEmissions)
        {
            if (Hears(listener, radar, reachFraction: 1f))
                args.Detections.Add(BuildDetection(listener, radar));
        }

        foreach (var jammer in Emissions.JammerEmissions)
        {
            if (Hears(listener, jammer, reachFraction: 1f))
                args.Detections.Add(BuildDetection(listener, jammer));
        }
    }
}