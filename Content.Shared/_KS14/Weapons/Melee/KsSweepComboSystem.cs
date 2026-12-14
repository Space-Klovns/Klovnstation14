using Content.Shared.CombatMode;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Turns a <see cref="KsSweepComboComponent"/> weapon's held wide swing into a sweep from where it was pressed to where
///     it is let go.
/// </summary>
/// <remarks>
/// The client raises <see cref="KsSweepStartEvent"/> on the press and, on letting go, asks <see cref="TryGetSweep"/>
///     which arc to hit and sends a wide swing with what is in it; the server already accepts any wide-swing target in
///     range and sight. The hit handler, run predicted and on the server alike, deals the extra damage and ends the
///     hold.
/// </remarks>
public sealed partial class KsSweepComboSystem : EntitySystem
{
    [Dependency] private SharedCombatModeSystem _combatMode = default!;
    [Dependency] private SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeAllEvent<KsSweepStartEvent>(OnSweepStart);
        SubscribeLocalEvent<KsSweepComboComponent, MeleeHitEvent>(OnMeleeHit);
    }

    private void OnSweepStart(KsSweepStartEvent msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user
            || !_combatMode.IsInCombatMode(user)
            || !_melee.TryGetWeapon(user, out var weaponUid, out _)
            || weaponUid != GetEntity(msg.Weapon)
            || !TryComp<KsSweepComboComponent>(weaponUid, out var combo))
        {
            return;
        }

        var aim = _transform.ToMapCoordinates(GetCoordinates(msg.Coordinates));
        var userPos = _transform.GetMapCoordinates(user);

        if (aim.MapId != userPos.MapId)
            return;

        var direction = aim.Position - userPos.Position;

        if (direction.LengthSquared() <= 0f)
            return;

        combo.SweepStart = direction.ToWorldAngle();
        Dirty(weaponUid, combo);
    }

    private void OnMeleeHit(EntityUid uid, KsSweepComboComponent component, MeleeHitEvent args)
    {
        // Only wide swings carry a direction.
        if (args.Direction is not { } direction)
            return;

        if (TryGetSweep((uid, component), direction.ToWorldAngle(), out var centre, out var arc))
        {
            args.BonusDamage += args.BaseDamage * (component.DamageMultiplier - 1f);
            component.PendingSweep = (centre, arc);
        }

        if (component.SweepStart == null)
            return;

        component.SweepStart = null;
        Dirty(uid, component);
    }

    /// <summary>
    /// Whether letting go of the held swing towards <paramref name="direction"/> now would sweep, and across which arc.
    /// </summary>
    /// <param name="centre">World direction of the middle of the sweep.</param>
    /// <param name="arc">Signed width of the sweep, from where the swing started round to <paramref name="direction"/>.</param>
    public bool TryGetSweep(Entity<KsSweepComboComponent?> weapon, Angle direction, out Angle centre, out Angle arc)
    {
        centre = default;
        arc = default;

        if (!Resolve(weapon, ref weapon.Comp, false) || weapon.Comp.SweepStart is not { } start)
            return false;

        var swept = Angle.ShortestDistance(start, direction).Theta;

        if (Math.Abs(swept) < Math.Abs(weapon.Comp.MinArc.Theta))
            return false;

        var maxArc = Math.Abs(weapon.Comp.MaxArc.Theta);
        arc = new Angle(Math.Clamp(swept, -maxArc, maxArc));
        centre = start + arc * 0.5;
        return true;
    }

    /// <summary>
    /// Takes the sweep the weapon just dealt, if it did, for its swing animation.
    /// </summary>
    public bool TryTakeSweep(Entity<KsSweepComboComponent?> weapon, out Angle centre, out Angle arc)
    {
        centre = default;
        arc = default;

        if (!Resolve(weapon, ref weapon.Comp, false) || weapon.Comp.PendingSweep is not { } sweep)
            return false;

        (centre, arc) = sweep;
        weapon.Comp.PendingSweep = null;
        return true;
    }
}
