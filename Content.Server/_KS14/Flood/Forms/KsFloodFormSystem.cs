using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Hive;
using Content.Server.Hands.Systems;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Buckle;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Mind;
using Content.Shared.Standing;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Arms new forms, heals the ones standing on carpet and describes them.
/// </summary>
public sealed partial class KsFloodFormSystem : KsSharedFloodFormSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private HandsSystem _handsSystem = default!;
    [Dependency] private KsFloodGrowthSystem _growthSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (!EntityManager.IsQueuedForDeletion(uid) && MobStateSystem.IsAlive(uid))
                TryHeal((uid, formComponent));
        }
    }

    /// <summary>
    /// Whether no player controls this body, nor owns it while disconnected.
    /// </summary>
    public bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !_mindSystem.TryGetMind(uid, out _, out _);

    private void TryHeal(Entity<KsFloodFormComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextHeal || ContainerSystem.IsEntityOrParentInContainer(entity.Owner))
            return;

        entity.Comp.NextHeal = _gameTiming.CurTime + entity.Comp.HealInterval;
        if (!_buckleSystem.IsBuckled(entity.Owner) && !_standingStateSystem.IsDown(entity.Owner) &&
            CarpetSystem.IsOnCarpet(entity))
            _damageableSystem.HealEvenly(entity.Owner, -entity.Comp.CarpetHealing);
    }

    [SubscribeLocalEvent(after: [typeof(HandsSystem)])]
    private void OnMapInit(Entity<KsFloodFormComponent> entity, ref MapInitEvent args)
    {
        _leadershipSystem.SilenceIfRecovering(entity);
        // Starting hands are created at MapInit. Never leave a loose gun
        // behind if another component prevented the starting loadout.
        if (entity.Comp.Weapon is not { } weapon)
            return;

        var gunUid = SpawnAtPosition(weapon, Transform(entity).Coordinates);
        if (!_handsSystem.TryPickupAnyHand(entity.Owner, gunUid, checkActionBlocker: false, animate: false))
            QueueDel(gunUid);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodFormComponent> entity, ref ExaminedEvent args)
    {
        if (!entity.Comp.Reanimated || !_growthSystem.CanSeeTimer(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodFormComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString("ks-flood-spent"));
    }
}
