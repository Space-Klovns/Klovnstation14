using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Purge;

/// <summary>
///     The raid map's purge clock (<see cref="KsRaidPurgeClockComponent"/>): the only way it is written.
/// </summary>
public abstract partial class SharedKsRaidPurgeSystem : EntitySystem
{
    protected void StartClock(
        Entity<KsRaidPurgeClockComponent> clock,
        ProtoId<KsRaidPurgeSequencePrototype> sequence,
        TimeSpan endTime,
        EntityCoordinates origin)
    {
        clock.Comp.Sequence = sequence;
        clock.Comp.EndTime = endTime;
        clock.Comp.Purging = false;
        clock.Comp.Origin = origin;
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
