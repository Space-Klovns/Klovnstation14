using Content.Server._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Robust.Shared.GameStates;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Keeps what only the hive may know from modified clients of everyone else, and sends it to a player who becomes
/// someone that may know it.
/// </summary>
public sealed partial class KsFloodHiveInfoSystem : EntitySystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    [SubscribeLocalEvent]
    private void OnGrowthGetStateAttempt(Entity<KsFloodGrowthComponent> entity, ref ComponentGetStateAttemptEvent args)
        => args.Cancelled |= !MaySend(args.Player);

    [SubscribeLocalEvent]
    private void OnSpentGetStateAttempt(Entity<KsFloodSpentComponent> entity, ref ComponentGetStateAttemptEvent args)
        => args.Cancelled |= !MaySend(args.Player);

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
        => Resend(args.Entity);

    /// <summary>
    /// Sends what was kept from the player of this entity, if it may now know it.
    /// </summary>
    public void Resend(EntityUid viewerUid)
    {
        if (!HasComp<ActorComponent>(viewerUid) || !_formSystem.CanSeeHiveInfo(viewerUid))
            return;

        var growths = AllEntityQuery<KsFloodGrowthComponent>();
        while (growths.MoveNext(out var uid, out var growthComponent))
        {
            Dirty(uid, growthComponent);
        }

        var spent = AllEntityQuery<KsFloodSpentComponent>();
        while (spent.MoveNext(out var uid, out var spentComponent))
        {
            Dirty(uid, spentComponent);
        }
    }

    // There is no player when the state is for a replay, which records everything.
    private bool MaySend(ICommonSession? player)
        => player == null || player.AttachedEntity is { } viewerUid && _formSystem.CanSeeHiveInfo(viewerUid);
}
