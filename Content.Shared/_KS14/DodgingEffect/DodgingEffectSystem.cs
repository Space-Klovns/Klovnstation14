using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.DodgingEffect;

public sealed partial class DodgingEffectSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _gameTiming.CurTime;

        var eqe = EntityQueryEnumerator<DodgingEffectComponent>();
        while (eqe.MoveNext(out var uid, out var component))
        {
            if (curTime >= component.TimeUntilFinished)
            {
                RemCompDeferred(uid, component);
                continue;
            }

            // Only a client draws the points, and one is recorded once, not again on every re-prediction of its tick.
            if (_netManager.IsServer || !_gameTiming.IsFirstTimePredicted)
                continue;

            DropFadedPoints(component, curTime);

            if (curTime < component.TimeUntilNextEffect)
                continue;

            component.TimeUntilNextEffect = curTime + component.Interval;
            component.Data.Add(new DodgingEffectPoint(Transform(uid).Coordinates, curTime));
        }
    }

    /// <summary>
    ///     Dodging again before the effect ends carries it on, so without this the points of a long burst would pile up.
    /// </summary>
    private static void DropFadedPoints(DodgingEffectComponent component, TimeSpan curTime)
    {
        // Oldest first, so the faded ones are all at the front.
        var faded = 0;
        while (faded < component.Data.Count && GetFade(component, component.Data[faded], curTime) >= 1f)
            faded++;

        component.Data.RemoveRange(0, faded);
    }

    /// <summary>
    ///     How far a point has faded, from 0 to 1. One dodge's points all fade together as the effect runs out; when more
    ///         dodges carry it on, each point fades by its own age instead.
    /// </summary>
    public static float GetFade(DodgingEffectComponent component, DodgingEffectPoint point, TimeSpan curTime)
    {
        // Not started, as when the component is added by hand: the times are at their extremes, and would overflow.
        if (component.StartTime == TimeSpan.MinValue || component.TimeUntilFinished <= component.StartTime)
            return 1f;

        var duration = component.TimeUntilFinished - component.StartTime;

        var fadeStart = point.Time < component.StartTime ? point.Time : component.StartTime;
        return (float)Math.Clamp((curTime - fadeStart) / duration, 0d, 1d);
    }

    // Did you know the VV attribute can be added to methods so they can be used with vvinvoke?
    [ViewVariables]
    public void AddEffect(EntityUid uid, TimeSpan interval, TimeSpan duration)
    {
        var component = EnsureComp<DodgingEffectComponent>(uid);
        component.Interval = interval;
        component.StartTime = _gameTiming.CurTime;
        component.TimeUntilNextEffect = TimeSpan.MinValue;
        component.TimeUntilFinished = _gameTiming.CurTime + duration;

        DirtyFields(uid, component, null, nameof(component.Interval), nameof(component.StartTime), nameof(component.TimeUntilNextEffect), nameof(component.TimeUntilFinished));
    }
}
