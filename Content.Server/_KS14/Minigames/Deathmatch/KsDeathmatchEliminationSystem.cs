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
            Eliminate(component, KsTemporaryBodyReleaseReason.Requested, beforeEnd: true);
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
        Eliminate(entity.Comp, KsTemporaryBodyReleaseReason.Requested, leftArena: entity, beforeEnd: true);
    }

    /// <param name="leftArena">When given, only a body that is outside the arena's map counts.</param>
    /// <param name="beforeEnd">
    ///     Only counts until the match is over. Dying or being moved off the arena in the end delay must not throw the
    ///         winner back to their ghost early: they stay in their body until the lobby closes. The mind leaving the body
    ///         always counts, since it has already gone.
    /// </param>
    private void Eliminate(KsDeathmatchPlayerComponent player, KsTemporaryBodyReleaseReason reason, EntityUid? leftArena = null, bool beforeEnd = false)
    {
        if (!_matchQuery.TryComp(player.Lobby, out var match))
            return;

        if (beforeEnd && match.Phase == KsDeathmatchPhase.Over)
            return;

        if (leftArena is { } body && (match.Arena is not { } arena || Transform(body).MapUid == arena))
            return;

        _deathmatch.Eliminate((player.Lobby, match), player.User, reason);
    }
}
