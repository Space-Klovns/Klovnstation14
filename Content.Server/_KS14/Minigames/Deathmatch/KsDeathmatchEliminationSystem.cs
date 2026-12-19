using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Shared.Mobs;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>Notices the ways a clone's player drops out of a match and tells <see cref="KsDeathmatchSystem"/>.</summary>
public sealed partial class KsDeathmatchEliminationSystem : EntitySystem
{
    [Dependency] private KsDeathmatchSystem _deathmatch = default!;
    [Dependency] private EntityQuery<KsDeathmatchComponent> _matchQuery = default!;

    // The clone dying: the corpse stays.
    // By-value event: no Entity<T> handler for it (RA0054).
    [SubscribeLocalEvent]
    private void OnMobStateChanged(EntityUid uid, KsDeathmatchPlayerComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            Eliminate(component, KsTemporaryBodyReleaseReason.Requested);
    }

    // The mind left the clone for any reason: ghosting, disconnecting, the clone being deleted, an admin taking over.
    [SubscribeLocalEvent]
    private void OnReleased(Entity<KsDeathmatchPlayerComponent> entity, ref KsTemporaryBodyReleasedEvent args)
    {
        Eliminate(entity.Comp, args.Reason);
    }

    // Leaving the arena's map (a teleport, a portal) is leaving the match.
    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<KsDeathmatchPlayerComponent> entity, ref EntParentChangedMessage args)
    {
        Eliminate(entity.Comp, KsTemporaryBodyReleaseReason.Requested, leftArena: entity);
    }

    /// <param name="leftArena">When given, only a body that is outside the arena's map counts.</param>
    private void Eliminate(KsDeathmatchPlayerComponent player, KsTemporaryBodyReleaseReason reason, EntityUid? leftArena = null)
    {
        if (!_matchQuery.TryComp(player.Lobby, out var match))
            return;

        if (leftArena is { } body && (match.Arena is not { } arena || Transform(body).MapUid == arena))
            return;

        _deathmatch.Eliminate((player.Lobby, match), player.User, reason);
    }
}
