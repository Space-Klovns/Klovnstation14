using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Purge;
using Content.Shared._KS14.PopupLocalization;
using System.Numerics;
using System.Threading;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     Leads a raid up to its purge, for rules with a <see cref="KsRaidPurgePresentationComponent"/>. The raid map's
///         <see cref="KsRaidPurgeClockComponent"/> follows the rule's end time (the client reads the time and stages from
///         it), and the sequence's stages are announced on the map as the time left reaches each mark, then the pulse
///         as the purge begins.
/// </summary>
/// <remarks>
///     To move the purge, move the rule's end (<c>KsExtractionRuleSystem.TrySetTimeRemaining</c>): the clock and the
///         schedule follow. A stage already announced is never said again; one ahead of the new end is said once when
///         the time reaches it; one the new end has already passed is skipped.
/// </remarks>
public sealed partial class KsRaidPurgeSystem : SharedKsRaidPurgeSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsRaidAnnouncementSystem _raidAnnouncementSystem = default!;
    [Dependency] private EntityQuery<KsRaidPurgePresentationComponent> _presentationQuery = default!;
    [Dependency] private EntityQuery<KsExtractionRuleComponent> _ruleQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidPurgeClockComponent> _clockQuery = default!;
    [Dependency] private EntityQuery<KsRaidPurgeScheduleComponent> _scheduleQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_presentationQuery.TryComp(args.RuleUid, out var presentationComponent)
            || !_raidMapQuery.TryComp(args.RaidMapUid, out var raidMapComponent)
            || !_gridQuery.TryComp(raidMapComponent.GridUid, out var gridComponent))
            return;

        var origin = _mapSystem.GridTileToLocal(raidMapComponent.GridUid, gridComponent, KsRaidTileSystem.FindCentre(raidMapComponent));
        var reach = GetFarCornerDistance((raidMapComponent.GridUid, gridComponent), _transformSystem.ToMapCoordinates(origin).Position);
        var clockComponent = EnsureComp<KsRaidPurgeClockComponent>(args.RaidMapUid);
        StartClock((args.RaidMapUid, clockComponent), presentationComponent.Sequence, args.EndTime, origin, reach);
        Reschedule((args.RaidMapUid, EnsureComp<KsRaidPurgeScheduleComponent>(args.RaidMapUid), clockComponent));
    }

    private float GetFarCornerDistance(Entity<MapGridComponent> grid, Vector2 originPosition)
    {
        var bounds = _transformSystem.GetWorldMatrix(grid.Owner).TransformBox(grid.Comp.LocalAABB);
        var farthest = 0f;
        foreach (var corner in new[] { bounds.BottomLeft, bounds.BottomRight, bounds.TopLeft, bounds.TopRight })
        {
            farthest = MathF.Max(farthest, (corner - originPosition).Length());
        }

        return farthest;
    }

    /// <summary>
    ///     The purge reaches as far as the pulse's front has spread.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetPurgeReach(ref KsRaidGetPurgeReachEvent args)
    {
        if (!_clockQuery.TryComp(args.RaidMapUid, out var clockComponent))
            return;

        args.Limited = true;
        args.Origin = GetOrigin(clockComponent).Position;
        args.Radius = GetFrontRadius(clockComponent, _gameTiming.CurTime) ?? 0f;
    }

    /// <summary>
    ///     The rule's end moved, or the purge began. (At the raid opening this comes before the clock exists, and is
    ///         ignored: <see cref="OnRaidStarted"/> follows.)
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPhaseChanged(ref KsRaidPhaseChangedEvent args)
    {
        if (!_ruleQuery.TryComp(args.RuleUid, out var ruleComponent)
            || ruleComponent.RaidMapUid is not { } raidMapUid
            || !_clockQuery.TryComp(raidMapUid, out var clockComponent)
            || !_scheduleQuery.TryComp(raidMapUid, out var scheduleComponent))
            return;

        switch (args.Phase)
        {
            case KsRaidPhase.Active:
                SetEndTime((raidMapUid, clockComponent), args.PhaseEnd);
                Reschedule((raidMapUid, scheduleComponent, clockComponent));
                break;
            case KsRaidPhase.Collapsing:
                SetPurging((raidMapUid, clockComponent));
                CancelTimer(scheduleComponent);
                scheduleComponent.Next = null;
                break;
        }
    }

    /// <summary>
    ///     The pulse. Also raised when an admin regenerates the raid, which ends it as a purge would.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        if (!_clockQuery.TryComp(args.RaidMapUid, out var clockComponent))
            return;

        var pulse = ProtoMan.Index(clockComponent.Sequence).Pulse;
        if (pulse.Announcement is { } announcement)
            _raidAnnouncementSystem.Announce(args.RaidMapUid, KsPopupMessage.Create(announcement), pulse.AnnouncementSound);
    }

    /// <summary>
    ///     Finds the next stage to announce for the time left now and sets a timer for it, in place of the last one. Run
    ///         when the end moves or a stage is said: nothing runs in between.
    /// </summary>
    private void Reschedule(Entity<KsRaidPurgeScheduleComponent, KsRaidPurgeClockComponent> map)
    {
        var now = _gameTiming.CurTime;
        var remaining = map.Comp2.EndTime - now;
        CancelTimer(map.Comp1);
        map.Comp1.Next = null;

        // Longest first: the first one not said that the time left is under is the next to come.
        foreach (var stage in ProtoMan.Index(map.Comp2.Sequence).Stages)
        {
            if (stage.Announcement == null || map.Comp1.Announced.Contains(stage.Remaining) || stage.Remaining >= remaining)
                continue;

            map.Comp1.Next = stage.Remaining;
            map.Comp1.Timer = new CancellationTokenSource();
            var uid = map.Owner;
            var mark = stage.Remaining;
            Robust.Shared.Timing.Timer.Spawn(remaining - mark, () => OnTimer(uid, mark), map.Comp1.Timer.Token);
            return;
        }
    }

    private void OnTimer(EntityUid uid, TimeSpan mark)
    {
        if (!TryComp(uid, out KsRaidPurgeScheduleComponent? scheduleComponent)
            || !_clockQuery.TryComp(uid, out var clockComponent)
            || scheduleComponent.Next != mark
            || clockComponent.Purging)
            return;

        AnnounceStage((uid, scheduleComponent, clockComponent), mark);
    }

    private static void CancelTimer(KsRaidPurgeScheduleComponent scheduleComponent)
    {
        scheduleComponent.Timer?.Cancel();
        scheduleComponent.Timer = null;
    }

    [SubscribeLocalEvent]
    private void OnScheduleShutdown(Entity<KsRaidPurgeScheduleComponent> entity, ref ComponentShutdown args)
    {
        CancelTimer(entity.Comp);
    }

    private void AnnounceStage(Entity<KsRaidPurgeScheduleComponent, KsRaidPurgeClockComponent> map, TimeSpan mark)
    {
        map.Comp1.Announced.Add(mark);
        foreach (var stage in ProtoMan.Index(map.Comp2.Sequence).Stages)
        {
            if (stage.Remaining != mark || stage.Announcement is not { } announcement)
                continue;

            var message = KsPopupMessage.Create(
                announcement,
                ("minutes", (int) stage.Remaining.TotalMinutes),
                ("seconds", (int) stage.Remaining.TotalSeconds));
            _raidAnnouncementSystem.Announce(map.Owner, message, stage.AnnouncementSound);
        }

        Reschedule(map);
    }
}
