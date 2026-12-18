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
        if (!_matchQuery.TryComp(entity.Comp.Lobby, out var match)
            || match.Arena is not { } arena
            || Transform(entity).MapUid == arena)
            return;

        _deathmatch.Eliminate((entity.Comp.Lobby, match), entity.Comp.User, KsTemporaryBodyReleaseReason.Requested);
    }

    private void Eliminate(KsDeathmatchPlayerComponent player, KsTemporaryBodyReleaseReason reason)
    {
        if (_matchQuery.TryComp(player.Lobby, out var match))
            _deathmatch.Eliminate((player.Lobby, match), player.User, reason);
    }
}
