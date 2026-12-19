using System.Linq;
using System.Numerics;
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
        if (!TryGetHoldOutAim(attacker, mousePos, out var attackerPos, out var direction))
            return;

        var target = KsPickHoldOutTarget(attackerPos, direction, attacker, meleeComponent.Range);
        RaisePredictiveEvent(new LightAttackEvent(GetNetEntity(target), GetNetEntity(weaponUid), GetNetCoordinates(coordinates)));
    }

    /// <summary>
    /// The first damageable thing along a weapon held out from <paramref name="attacker"/> towards
    ///     <paramref name="aim"/>, within <paramref name="range"/>, or null if none.
    /// </summary>
    public EntityUid? KsPickHoldOutTarget(EntityUid attacker, MapCoordinates aim, float range)
    {
        return TryGetHoldOutAim(attacker, aim, out var attackerPos, out var direction)
            ? KsPickHoldOutTarget(attackerPos, direction, attacker, range)
            : null;
    }

    /// <summary>
    /// Where <paramref name="attacker"/> is and which way it points at <paramref name="aim"/>, unless the aim is on
    ///     another map or right on top of it.
    /// </summary>
    private bool TryGetHoldOutAim(EntityUid attacker, MapCoordinates aim, out MapCoordinates attackerPos, out Vector2 direction)
    {
        attackerPos = TransformSystem.GetMapCoordinates(attacker);
        direction = aim.Position - attackerPos.Position;
        return aim.MapId == attackerPos.MapId && direction.LengthSquared() > 0f;
    }

    private EntityUid? KsPickHoldOutTarget(MapCoordinates attackerPos, Vector2 direction, EntityUid attacker, float range)
    {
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
