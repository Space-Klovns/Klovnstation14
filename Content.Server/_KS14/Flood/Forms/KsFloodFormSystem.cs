using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Examine;
using Content.Shared.Mind;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Describes forms, and tells whether a player controls one.
/// </summary>
public sealed partial class KsFloodFormSystem : KsSharedFloodFormSystem
{
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;

    /// <summary>
    /// Whether no player controls this body, nor owns it while disconnected.
    /// </summary>
    public bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !_mindSystem.TryGetMind(uid, out _, out _);

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodFormComponent> entity, ref MapInitEvent args)
        => _leadershipSystem.SilenceIfRecovering(entity);

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodFormComponent> entity, ref ExaminedEvent args)
    {
        if (!entity.Comp.Reanimated || !CanSeeHiveInfo(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodFormComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString("ks-flood-spent"));
    }
}
