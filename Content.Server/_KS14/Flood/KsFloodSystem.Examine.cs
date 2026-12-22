using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood;
using Content.Shared.Examine;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [SubscribeLocalEvent]
    private void OnFormExamined(EntityUid uid, KsFloodFormComponent form, ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsFloodFormComponent), KsExaminePriority.State))
        {
            if (form.Members > 1)
                args.PushMarkup(Loc.GetString("ks-flood-swarm-count", ("count", form.Members)));
            if (form.Host is { } host && !TerminatingOrDeleted(host) && Buckle.IsBuckled(uid))
                args.PushMarkup(Loc.GetString(State.IsDead(host) ? "ks-flood-examine-converting" : "ks-flood-examine-feeding"));
            if (form.Reanimated && _growthSystem.CanSeeTimer(args.Examiner))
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
