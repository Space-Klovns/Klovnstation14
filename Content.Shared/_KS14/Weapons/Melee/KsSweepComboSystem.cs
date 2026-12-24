using Content.Shared.CombatMode;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Weapons.Melee;

/// <summary>
/// Turns a <see cref="KsSweepComboComponent"/> weapon's held wide swing into a sweep from where it was pressed to where
///     it is let go.
/// </summary>
/// <remarks>
/// The client raises <see cref="KsSweepStartEvent"/> on the press and, on letting go, asks <see cref="TryGetSweep"/>
///     which arc to hit and sends a wide swing with what is in it; the server already accepts any wide-swing target in
///     range and sight. Run predicted and on the server alike, the swing's lunge takes the sweep's arc
///     (<see cref="KsGetMeleeLungeArcEvent"/>), and its hit deals the extra damage and ends the hold.
/// </remarks>
public sealed partial class KsSweepComboSystem : EntitySystem
{
    [Dependency] private SharedCombatModeSystem _combatModeSystem = default!;
    [Dependency] private SharedMeleeWeaponSystem _meleeWeaponSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<KsSweepComboComponent> _sweepComboQuery = default!;
    [Dependency] private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeAllEvent<KsSweepStartEvent>(OnSweepStart);
    }

    private void OnSweepStart(KsSweepStartEvent msg, EntitySessionEventArgs args)
    {
        // The client's word, and a position's NaN arrives as sent.
        var coordinates = GetCoordinates(msg.Coordinates);
        if (!_transformSystem.IsValid(coordinates))
            return;

        if (args.SenderSession.AttachedEntity is not { } user ||
            !_combatModeSystem.IsInCombatMode(user) ||
            !_meleeWeaponSystem.TryGetWeapon(user, out var weaponUid, out _) ||
            weaponUid != GetEntity(msg.Weapon) ||
            !_sweepComboQuery.TryComp(weaponUid, out var sweepComboComponent) ||
            !TryGetDirection(user, _transformSystem.ToMapCoordinates(coordinates), out var direction))
        {
            return;
        }

        sweepComboComponent.SweepStart = direction;
        Dirty(weaponUid, sweepComboComponent);
    }

    /// <summary>
    /// The slash runs from +arc/2 to -arc/2 about the sweep's middle, flipped for a left swing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetLungeArc(Entity<KsSweepComboComponent> entity, ref KsGetMeleeLungeArcEvent args)
    {
        if (!args.Heavy ||
            !_meleeWeaponQuery.TryComp(entity, out var meleeWeaponComponent) ||
            !TryGetDirection(args.User, args.Coordinates, out var direction) ||
            !TryGetSweep(entity!, direction, out var centre, out var arc))
        {
            return;
        }

        args.Angle = meleeWeaponComponent.SwingLeft ? arc : -arc;
        args.Coordinates = _transformSystem.GetMapCoordinates(args.User).Offset(centre.ToWorldVec() * meleeWeaponComponent.Range);
    }

    [SubscribeLocalEvent]
    private void OnMeleeHit(Entity<KsSweepComboComponent> entity, ref MeleeHitEvent args)
    {
        // Only wide swings carry a direction.
        if (args.Direction is not { } direction)
            return;

        if (TryGetSweep(entity!, direction.ToWorldAngle(), out _, out _))
            args.BonusDamage += args.BaseDamage * (entity.Comp.DamageMultiplier - 1f);

        if (entity.Comp.SweepStart == null)
            return;

        entity.Comp.SweepStart = null;
        Dirty(entity);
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

        if (!_sweepComboQuery.Resolve(weapon, ref weapon.Comp, false) || weapon.Comp.SweepStart is not { } start)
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
    /// Whether a lunge across <paramref name="arc"/> is a sweep rather than the weapon's own swing across
    ///     <paramref name="weaponArc"/>, for a client drawing one another player swung: lunges carry only their arc.
    /// </summary>
    public bool IsSweepArc(Entity<KsSweepComboComponent?> weapon, Angle arc, Angle weaponArc)
    {
        return _sweepComboQuery.Resolve(weapon, ref weapon.Comp, false) &&
               !arc.EqualsApprox(weaponArc) &&
               Math.Abs(arc.Theta) >= Math.Abs(weapon.Comp.MinArc.Theta);
    }

    private bool TryGetDirection(EntityUid user, MapCoordinates aim, out Angle direction)
    {
        direction = default;
        var userPosition = _transformSystem.GetMapCoordinates(user);

        if (aim.MapId != userPosition.MapId)
            return false;

        var offset = aim.Position - userPosition.Position;

        var distanceSquared = offset.LengthSquared();
        if (!float.IsFinite(distanceSquared) || distanceSquared <= 0f)
            return false;

        direction = offset.ToWorldAngle();
        return true;
    }
}
