using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood;
using Content.Shared.Examine;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [SubscribeLocalEvent]
    private void OnFormExamined(EntityUid uid, KsFloodFormComponent form, ExaminedEvent args)
    {
        if (!form.Reanimated || !_growthSystem.CanSeeTimer(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodFormComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString("ks-flood-spent"));
    }
}
