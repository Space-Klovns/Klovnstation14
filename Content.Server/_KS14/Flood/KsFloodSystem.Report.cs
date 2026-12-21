using Content.Server.Chat.Systems;
using Content.Server.Station.Systems;
using Content.Server.Roles;
using Content.Shared.Examine;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private ChatSystem _floodChat = default!;
    [Dependency] private StationSystem _floodStations = default!;
    private int _biomassTiles;
    private int _infestationStage;
    private readonly Dictionary<EntityUid, int> _announcedStages = new();

    // Milestones use current carpet and lifetime converted hosts. Stages do not
    // regress when a growth is destroyed, so the same warning cannot spam crew.
    internal static int InfestationStage(int biomass, int infected)
        => biomass >= 150 || infected >= 12 ? 3 :
           biomass >= 60 || infected >= 5 ? 2 :
           biomass >= 20 || infected >= 2 ? 1 : 0;

    private string _directive = string.Empty;
    private TimeSpan _nextReport;
    private TimeSpan _nextDirective;

    [SubscribeLocalEvent]
    private void OnBriefing(Entity<KsFloodRoleComponent> ent, ref GetBriefingEvent args)
    {
        args.Append(Loc.GetString("ks-flood-goal"));
        args.Append(Loc.GetString("ks-flood-rules"));
    }

    [SubscribeLocalEvent]
    private void OnDirective(Entity<KsFloodFormComponent> ent, ref KsFloodDirectiveMessage args)
    {
        if (args.Actor != ent.Owner || ent.Comp.Form != FloodForm.Overseer || !State.IsAlive(ent.Owner) ||
            !_hiveUi.IsUiOpen(ent.Owner, KsFloodUiKey.Hive, ent.Owner) || _time.CurTime < _nextDirective ||
            args.Text is not { Length: <= KsFloodDirectiveMessage.MaxLength } text)
            return;

        foreach (var character in text)
        {
            if (char.IsControl(character))
                return;
        }

        _directive = text.Trim();
        _nextDirective = _time.CurTime + TimeSpan.FromSeconds(2);
        _nextReport = TimeSpan.Zero;
    }

    // Send directly to the actor. An ordinary BUI state would also reach
    // other players in view of this body.
    private void UpdateReports(TimeSpan now)
    {
        if (now < _nextReport)
            return;

        _nextReport = now + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        var living = 0;
        var units = 0;
        var infectors = 0;
        List<EntityUid>? viewers = null;
        while (query.MoveNext(out var uid, out var form))
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !State.IsAlive(uid))
                continue;

            living += form.Members;
            if (IsAutonomous(uid))
            {
                if (form.Form == FloodForm.Infector)
                    infectors += form.Members;
                else
                    units += form.Members;
            }
            else if (_hiveUi.IsUiOpen(uid, KsFloodUiKey.Hive, uid))
                (viewers ??= new List<EntityUid>()).Add(uid);
        }

        _biomassTiles = 0;
        var stationCarpet = new Dictionary<EntityUid, (EntityUid Source, int Count)>();
        var carpets = EntityQueryEnumerator<KsBiomassComponent>();
        while (carpets.MoveNext(out var carpet, out var mass))
        {
            if (!mass.Floor || !Transform(carpet).Anchored || EntityManager.IsQueuedForDeletion(carpet))
                continue;
            _biomassTiles++;
            if (_floodStations.GetOwningStation(carpet) is not { } station)
                continue;
            var count = stationCarpet.GetValueOrDefault(station).Count + 1;
            stationCarpet[station] = (carpet, count);
        }

        _infestationStage = Math.Max(_infestationStage, InfestationStage(_biomassTiles, _infectedHosts));
        foreach (var (station, coverage) in stationCarpet)
        {
            var stage = InfestationStage(coverage.Count, _infectedHosts);
            if (stage <= _announcedStages.GetValueOrDefault(station))
                continue;
            _announcedStages[station] = stage;
            _floodChat.DispatchStationAnnouncement(coverage.Source, Loc.GetString($"ks-flood-alert-{stage}"),
                Loc.GetString("ks-flood-alert-sender"), colorOverride: Color.Orange);
        }

        if (viewers == null)
            return;

        var growing = 0;
        var nests = EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (nests.MoveNext(out var nest, out _))
        {
            if (!EntityManager.IsQueuedForDeletion(nest))
                growing++;
        }

        foreach (var viewer in viewers)
        {
            var report = new KsFloodReportMessage(_infectedHosts, growing, living, units, infectors, _biomassTiles, _infestationStage, _directive);
            _hiveUi.ServerSendUiMessage(viewer, KsFloodUiKey.Hive, report, viewer);
        }
    }

    [SubscribeLocalEvent]
    private void OnFormExamined(EntityUid uid, KsFloodFormComponent form, ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsFloodFormComponent), KsExaminePriority.State))
        {
            if (form.Members > 1)
                args.PushMarkup(Loc.GetString("ks-flood-swarm-count", ("count", form.Members)));
            if (form.Host is { } host && !TerminatingOrDeleted(host) && Buckle.IsBuckled(uid))
                args.PushMarkup(Loc.GetString(State.IsDead(host) ? "ks-flood-examine-converting" : "ks-flood-examine-feeding"));
            if (form.Reanimated && CanSeeGrowthTimer(args.Examiner))
                args.PushMarkup(Loc.GetString("ks-flood-spent"));
        }
    }

    [SubscribeLocalEvent]
    private void OnHostExamined(Entity<KsFloodHostComponent> ent, ref ExaminedEvent args)
    {
        if (TerminatingOrDeleted(ent.Comp.Infector) || !Buckle.IsBuckled(ent.Comp.Infector))
            return;

        using (args.PushKsGroup(nameof(KsFloodHostComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString(State.IsDead(ent.Owner) ? "ks-flood-examine-host-dead" : "ks-flood-examine-host-living"));
    }
}
