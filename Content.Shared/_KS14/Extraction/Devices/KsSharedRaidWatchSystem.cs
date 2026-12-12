using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Random.Helpers;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     The chronometer's dial, run by both: what it says on examine, from the raid state the server networks on it,
///         and the buzz's popup, which the holder's client shows on its own clock and the server sends to be matched
///         to it. Setting the raid state is the server's alone.
/// </summary>
public abstract partial class KsSharedRaidWatchSystem : EntitySystem
{
    [Dependency] protected IGameTiming _timing = default!;
    [Dependency] protected SharedPopupSystem _popupSystem = default!;
    [Dependency] protected SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;

    private static readonly LocId BuzzMessage = "ks-extraction-watch-buzz";
    protected static readonly LocId StaticMessage = "ks-extraction-watch-static";

    private static readonly LocId IdleMessage = "ks-extraction-watch-examine-idle";
    private static readonly LocId TimeMessage = "ks-extraction-watch-examine-time";
    private static readonly LocId ExaminePurgeMessage = "ks-extraction-watch-examine-purge";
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
                args.PushMarkup(Loc.GetString(ExaminePurgeMessage));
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
    ///     Networks the open raid's warnings and map, or clears them with an empty list and null.
    /// </summary>
    protected void SetSchedule(Entity<KsRaidWatchComponent> watch, IReadOnlyList<TimeSpan> warnings, EntityUid? raidMapUid)
    {
        watch.Comp.Warnings = new List<TimeSpan>(warnings);
        watch.Comp.RaidMapUid = raidMapUid;
        Dirty(watch);
    }

    /// <summary>
    ///     Networks when the routine buzz is next due.
    /// </summary>
    protected void SetNextBuzz(Entity<KsRaidWatchComponent> watch, TimeSpan nextBuzz)
    {
        if (watch.Comp.NextBuzz == nextBuzz)
            return;

        watch.Comp.NextBuzz = nextBuzz;
        Dirty(watch);
    }

    /// <summary>
    ///     The buzz's popup to the holder alone: the time left, or static where the dial is garbled. Shown by the
    ///         holder's client on the tick it is due and sent by the server on the same tick, which the client matches
    ///         to its own rather than showing twice: same key, arguments, type and tick.
    /// </summary>
    protected void PopupBuzz(Entity<KsRaidWatchComponent> watch, EntityUid holderUid, TimeSpan remaining)
    {
        if (watch.Comp.Garbled)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(StaticMessage), holderUid, holderUid, type: PopupType.Small);
            return;
        }

        var (minutes, seconds) = SplitTime(remaining);
        _popupSystem.PopupEntity(
            KsPopupMessage.Create(BuzzMessage, ("minutes", minutes), ("seconds", seconds)),
            holderUid,
            holderUid,
            type: PopupType.MediumCaution);
    }

    /// <summary>
    ///     The mob holding the watch in a hand or wearing it in a slot, a pocket included. Not one with it in a bag.
    /// </summary>
    protected bool FindHolder(EntityUid watchUid, out EntityUid holderUid)
    {
        holderUid = EntityUid.Invalid;

        if (!_containerSystem.TryGetContainingContainer((watchUid, null, null), out var container))
            return false;

        if (!_inventorySystem.TryGetSlot(container.Owner, container.ID, out _)
            && !_handsSystem.IsHolding(container.Owner, watchUid))
            return false;

        holderUid = container.Owner;
        return true;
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
