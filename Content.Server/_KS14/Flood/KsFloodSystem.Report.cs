using Content.Server.Roles;
using Content.Shared.Examine;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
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
            var report = new KsFloodReportMessage(_infectedHosts, growing, living, units, infectors, _directive);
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
