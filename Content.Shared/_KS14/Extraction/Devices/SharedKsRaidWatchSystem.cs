using Content.Shared._KS14.Random.Helpers;
using Content.Shared.Examine;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     The chronometer's dial, run by both: what it says on examine, from the raid state the server networks on it.
///         Setting that state and buzzing the holder are the server's alone.
/// </summary>
public abstract partial class SharedKsRaidWatchSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    private static readonly LocId IdleMessage = "ks-extraction-watch-examine-idle";
    private static readonly LocId TimeMessage = "ks-extraction-watch-examine-time";
    private static readonly LocId PurgeMessage = "ks-extraction-watch-examine-purge";
    private static readonly LocId GarbledMessage = "ks-extraction-watch-examine-garbled";

    /// <summary>
    ///     What the garbled dial flickers through: any minute a clock can show, any second.
    /// </summary>
    private const int GarbledMinutes = 100;
    private const int GarbledSeconds = 60;

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidWatchComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (entity.Comp.Garbled)
        {
            // Seeded by the tick: the nonsense changes from one look to the next, and is the same on both sides within one.
            var garbledRandom = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
                (int) _timing.CurTick.Value,
                KsSharedRandomExtensions.GetNetId(entity.Owner, EntityManager));
            args.PushMarkup(Loc.GetString(
                GarbledMessage,
                ("minutes", garbledRandom.Next(GarbledMinutes)),
                ("seconds", garbledRandom.Next(GarbledSeconds))));
            return;
        }

        if (entity.Comp.Racing)
            args.PushMarkup(Loc.GetString(entity.Comp.ExamineRacing));

        switch (entity.Comp.Phase)
        {
            case KsRaidWatchPhase.Active:
                var (minutes, seconds) = SplitTime(entity.Comp.EndTime - _timing.CurTime);
                args.PushMarkup(Loc.GetString(TimeMessage, ("minutes", minutes), ("seconds", seconds)));
                break;
            case KsRaidWatchPhase.Purging:
                args.PushMarkup(Loc.GetString(PurgeMessage));
                break;
            default:
                args.PushMarkup(Loc.GetString(IdleMessage));
                break;
        }
    }

    /// <summary>
    ///     Whole minutes and the seconds past them, the time rounded up to the second and floored at nothing.
    /// </summary>
    protected static (int Minutes, int Seconds) SplitTime(TimeSpan time)
    {
        var totalSeconds = Math.Max(0, (int) Math.Ceiling(time.TotalSeconds));
        return (totalSeconds / 60, totalSeconds % 60);
    }

    /// <summary>
    ///     Networks what the rule's raids are doing to the watch, if it changed.
    /// </summary>
    protected void SetRaidState(Entity<KsRaidWatchComponent> watch, KsRaidWatchPhase phase, TimeSpan endTime)
    {
        if (watch.Comp.Phase == phase && watch.Comp.EndTime == endTime)
            return;

        watch.Comp.Phase = phase;
        watch.Comp.EndTime = endTime;
        Dirty(watch);
    }

    /// <summary>
    ///     Networks whether the dial reads nonsense, if it changed.
    /// </summary>
    protected void SetGarbled(Entity<KsRaidWatchComponent> watch, bool garbled)
    {
        if (watch.Comp.Garbled == garbled)
            return;

        watch.Comp.Garbled = garbled;
        Dirty(watch);
    }

    /// <summary>
    ///     Networks whether the watch is ticking, if it changed.
    /// </summary>
    protected void SetRacing(Entity<KsRaidWatchComponent> watch, bool racing)
    {
        if (watch.Comp.Racing == racing)
            return;

        watch.Comp.Racing = racing;
        Dirty(watch);
    }
}
