using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Whitelist;
using Robust.Shared.Map;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    [Dependency] private EntityWhitelistSystem _ksWhitelistSystem = default!;
    [Dependency] private EntityQuery<MobStateComponent> _ksMobStateQuery = default!;

    /// <summary>
    /// The unarmed alt-attack of a <see cref="KsShoveOrSwingComponent"/> creature.
    /// </summary>
    /// <param name="clickedUid">What is directly under the cursor, if anything.</param>
    public void KsShoveOrSwing(Entity<KsShoveOrSwingComponent> entity, EntityUid? clickedUid, EntityCoordinates coordinates,
        MeleeWeaponComponent weaponComponent)
    {
        if (clickedUid is { } targetUid && targetUid != entity.Owner && _ksMobStateQuery.HasComp(targetUid) &&
            !_ksWhitelistSystem.IsWhitelistPass(entity.Comp.SwingAt, targetUid) &&
            // A shove that cannot land spends the cooldown and does nothing.
            InRange(entity, targetUid, weaponComponent.Range, session: null))
        {
            RaisePredictiveEvent(new DisarmAttackEvent(GetNetEntity(targetUid), GetNetCoordinates(coordinates)));
            return;
        }

        ClientHeavyAttack(entity, coordinates, entity, weaponComponent);
    }
}
