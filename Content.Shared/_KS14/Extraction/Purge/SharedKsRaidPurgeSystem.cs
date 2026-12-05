using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Purge;

/// <summary>
///     The raid map's purge clock (<see cref="KsRaidPurgeClockComponent"/>): the only way it is written.
/// </summary>
public abstract partial class SharedKsRaidPurgeSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     How far the pulse's front has spread from the origin at <paramref name="time"/>: null before the pulse, and
    ///         infinite once it has covered the facility (<see cref="KsRaidPurgeClockComponent.Reach"/>).
    /// </summary>
    public float? GetFrontRadius(KsRaidPurgeClockComponent clockComponent, TimeSpan time)
    {
        if (time < clockComponent.EndTime)
            return null;

        var radius = (float) (time - clockComponent.EndTime).TotalSeconds * ProtoMan.Index(clockComponent.Sequence).Pulse.Speed;
        return radius >= clockComponent.Reach ? float.PositiveInfinity : radius;
    }

    /// <summary>
    ///     Where the pulse starts from, on the map.
    /// </summary>
    public MapCoordinates GetOrigin(KsRaidPurgeClockComponent clockComponent)
    {
        return _transformSystem.ToMapCoordinates(clockComponent.Origin);
    }

    protected void StartClock(
        Entity<KsRaidPurgeClockComponent> clock,
        ProtoId<KsRaidPurgeSequencePrototype> sequence,
        TimeSpan endTime,
        EntityCoordinates origin,
        float reach)
    {
        clock.Comp.Sequence = sequence;
        clock.Comp.EndTime = endTime;
        clock.Comp.Purging = false;
        clock.Comp.Origin = origin;
        clock.Comp.Reach = reach;
        Dirty(clock);
    }

    protected void SetEndTime(Entity<KsRaidPurgeClockComponent> clock, TimeSpan endTime)
    {
        if (clock.Comp.EndTime == endTime)
            return;

        clock.Comp.EndTime = endTime;
        Dirty(clock);
    }

    protected void SetPurging(Entity<KsRaidPurgeClockComponent> clock)
    {
        if (clock.Comp.Purging)
            return;

        clock.Comp.Purging = true;
        Dirty(clock);
    }
}
