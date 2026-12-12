using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking;
using Content.Shared.Players;
using Robust.Shared.Player;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     When a body becomes a player's raid body: at once, for a rule that makes the whole round contractors (or, at the hub, its station), and
///         otherwise when it first goes into a raid. Either way the claim stays after the raid and the rule are gone.
/// </summary>
public sealed partial class KsExtractionRuleSystem
{
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _raidBodyQuery = default!;

    // Class event: broadcast, by value.
    [SubscribeLocalEvent]
    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out _, out _, out var component, out _))
        {
            if (!component.ClaimAllSpawns && (component.HubStationUid == null || component.HubStationUid != args.Station))
                continue;

            // Every body a player is given in this round is theirs alone; see the ownership system.
            _ownershipSystem.SetOwner(args.Mob, args.Player.UserId);
            return;
        }
    }

    /// <summary>
    ///     A body sent into a raid is its player's raid body from then on, if it was not already: a body claimed at
    ///         spawn is left as it is, and a mob with no player has nobody to claim it for.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidDeployed(ref KsRaidDeployedEvent args)
    {
        if (_raidBodyQuery.HasComp(args.MobUid) || !_actorQuery.TryComp(args.MobUid, out var actorComponent))
            return;

        _ownershipSystem.SetOwner(args.MobUid, actorComponent.PlayerSession.UserId);
    }
}
