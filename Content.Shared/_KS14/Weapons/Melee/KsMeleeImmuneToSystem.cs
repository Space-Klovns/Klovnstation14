using Content.Shared.Interaction.Events;
using Content.Shared.Whitelist;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Refuses the melee attacks that a <see cref="KsMeleeImmuneToComponent"/> is safe from.
/// </summary>
public sealed partial class KsMeleeImmuneToSystem : EntitySystem
{
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;

    // Light attacks and shoves.
    [SubscribeLocalEvent]
    private void OnGettingAttackedAttempt(Entity<KsMeleeImmuneToComponent> entity, ref GettingAttackedAttemptEvent args)
        => args.Cancelled |= _whitelistSystem.IsWhitelistPass(entity.Comp.Attackers, args.Attacker);

    [SubscribeLocalEvent]
    private void OnCanWideSwingHit(Entity<KsMeleeImmuneToComponent> entity, ref KsCanWideSwingHitEvent args)
        => args.Cancelled |= _whitelistSystem.IsWhitelistPass(entity.Comp.Attackers, args.User);
}
