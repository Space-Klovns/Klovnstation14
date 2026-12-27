using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Weapons.Hitscan.Events;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Shared._KS14.Weapons.Hitscan;

/// <summary>
///     Raised on a hitscan shot that hit something, for what is added to its damage, and then on its shooter, for what
///         scales the whole of it, just before that damage is applied: what the damage becomes. The hitscan counterpart of the mutable <c>ProjectileHitEvent</c>, which bullets have and hitscan
///         had nothing like. Pure: handlers only add to, scale or replace <see cref="Damage"/>.
/// </summary>
[ByRefEvent]
public record struct KsHitscanDamageModifyEvent(HitscanRaycastFiredData Data, DamageSpecifier Damage);

/// <summary>
///     Raised on the shooter of a hitscan shot after it damaged what it hit.
/// </summary>
[ByRefEvent]
public readonly record struct KsShooterHitscanHitEvent(HitscanRaycastFiredData Data, DamageSpecifier DamageDealt);

/// <summary>
///     Broadcast on the server for a hitscan shot with a shooter, once its ray has been cast and before what it hit is
///         picked from <see cref="Results"/>: what the ray is taken to have crossed, nearest first. The server puts the
///         mobs a lagging shooter aimed at back where that shooter saw them. Pure: handlers only change
///         <see cref="Results"/>, and leave it nearest first, and <see cref="Lag"/>.
/// </summary>
/// <param name="Direction">The way the ray goes, normalised.</param>
/// <param name="CollisionMask">What the ray collides with.</param>
[ByRefEvent]
public record struct KsModifyHitscanRaycastResultsEvent(
    EntityUid Shooter,
    MapId MapId,
    Vector2 Origin,
    Vector2 Direction,
    float MaxDistance,
    int CollisionMask,
    List<RayCastResults> Results)
{
    /// <summary>
    ///     How far behind the server the shooter saw the world: what the ray crossed is judged by how it looked to them.
    ///         Set by the handler that rewinds <see cref="Results"/>.
    /// </summary>
    public TimeSpan Lag;
}

/// <summary>
///     Broadcast on both sides for a hitscan shot, after every correction to its ray and before what it hits is picked
///         from <see cref="Results"/>. Pure: handlers only remove from <see cref="Results"/> what the shot passes through.
/// </summary>
/// <param name="Shooter">Who fires the shot, or the gun if nobody does.</param>
/// <param name="Target">What the shot is aimed at, if anything.</param>
/// <param name="Results">What the ray crosses, nearest first.</param>
[ByRefEvent]
public readonly record struct KsModifyHitscanTargetsEvent(EntityUid Shooter, EntityUid? Target, List<RayCastResults> Results);
