using Content.Server._KS14.NPC.Squad;
using Content.Shared._KS14.Random.Helpers;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Friendly fire for the untrained: an NPC with <see cref="KsNpcFairnessComponent.FriendlyFire"/> sometimes shoots with a
///         friend in its line (<see cref="KsCanFireThroughFriendEvent"/>, from <see cref="NpcSquadFireLaneSystem"/>), where any
///         other NPC holds the shot. Whether its rounds then hit the friend is the rounds' business: a projectile from a
///         <c>KsFactionCollisionShooter</c> still passes through its own side.
///     <para>
///         The decision is a pure function of the NPC and the spell of <see cref="KsNpcFriendlyFireSettings.SpellTime"/> it
///             falls in, so the check before a shot and the one as each round goes agree, and a whole burst is taken or held.
///     </para>
/// </summary>
public sealed partial class KsNpcFriendlyFireSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;

    [SubscribeLocalEvent]
    private void OnCanFireThroughFriend(Entity<KsNpcFairnessComponent> entity, ref KsCanFireThroughFriendEvent args)
    {
        args.CanFire |= FiresAnyway(entity.AsNullable());
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> fires with a friend in the way, in the spell it is in now. Never, without settings.
    /// </summary>
    public bool FiresAnyway(Entity<KsNpcFairnessComponent?> entity)
    {
        if (!_fairnessQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            entity.Comp.FriendlyFire is not { } settings ||
            settings.FireAnywayChance <= 0f)
        {
            return false;
        }

        if (settings.FireAnywayChance >= 1f)
            return true;

        var spellTicks = Math.Max(1L, settings.SpellTime.Ticks);
        var spell = _gameTiming.CurTime.Ticks / spellTicks;
        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed((int) entity.Owner.Id, (int) spell, (int) (spell >> 32));
        return random.NextDouble() < settings.FireAnywayChance;
    }
}
