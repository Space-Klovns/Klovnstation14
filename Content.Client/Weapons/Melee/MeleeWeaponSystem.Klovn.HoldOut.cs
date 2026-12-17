using System.Linq;
using Content.Client._KS14.Weapons.Melee;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.Damage.Components;
using Content.Shared.Physics;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Client.Weapons.Melee;

// Weapons held out, which hit what is along them, and sweep combos, whose wide swing is held.
public sealed partial class MeleeWeaponSystem
{
    [Dependency] private KsHoldOutMeleeSystem _holdOutMelee = default!;
    [Dependency] private KsSweepComboSystem _ksSweepCombo = default!;
    [Dependency] private SharedPhysicsSystem _ksPhysics = default!;
    [Dependency] private KsSweepComboVisualsSystem _ksSweepVisuals = default!;

    /// <summary>
    /// The sweep-combo weapon whose wide swing is held now, to swing when it is let go.
    /// </summary>
    private EntityUid? _ksSweepHeld;

    /// <summary>
    /// Light-attacks the first damageable thing along a held-out weapon, towards the cursor however far it is.
    /// The server still checks the target is in range and sight.
    /// </summary>
    private void ClientHoldOutAttack(EntityUid attacker, MapCoordinates mousePos, EntityCoordinates coordinates, EntityUid weaponUid, MeleeWeaponComponent meleeComponent)
    {
        var attackerPos = TransformSystem.GetMapCoordinates(attacker);

        if (mousePos.MapId != attackerPos.MapId)
            return;

        var direction = mousePos.Position - attackerPos.Position;

        if (direction.LengthSquared() <= 0f)
            return;

        var target = KsPickHoldOutTarget(attacker, mousePos, meleeComponent.Range);
        RaisePredictiveEvent(new LightAttackEvent(GetNetEntity(target), GetNetEntity(weaponUid), GetNetCoordinates(coordinates)));
    }

    /// <summary>
    /// The first damageable thing along a weapon held out from <paramref name="attacker"/> towards
    ///     <paramref name="aim"/>, within <paramref name="range"/>, or null if none.
    /// </summary>
    public EntityUid? KsPickHoldOutTarget(EntityUid attacker, MapCoordinates aim, float range)
    {
        var attackerPos = TransformSystem.GetMapCoordinates(attacker);
        var direction = aim.Position - attackerPos.Position;

        if (aim.MapId != attackerPos.MapId || direction.LengthSquared() <= 0f)
            return null;

        // Nearest first: a ray's hits come back in no particular order, and ArcRayCast keeps only those as near as the
        // first it is given, which can be a wall behind the target.
        var ray = new CollisionRay(attackerPos.Position, direction.Normalized(), (int)(CollisionGroup.MobMask | CollisionGroup.Opaque));
        var hits = _ksPhysics.IntersectRay(attackerPos.MapId, ray, range, attacker, false).ToList();
        hits.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        foreach (var hit in hits)
        {
            if (!HasComp<DamageableComponent>(hit.HitEntity))
                continue;

            return Interaction.InRangeUnobstructed(attacker, hit.HitEntity, range + 0.1f, overlapCheck: false) ? hit.HitEntity : null;
        }

        return null;
    }
}
