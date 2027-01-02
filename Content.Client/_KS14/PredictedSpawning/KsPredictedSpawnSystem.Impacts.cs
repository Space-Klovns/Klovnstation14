using Content.Shared._KS14.Damage.Pending;
using Content.Shared._KS14.Impacts;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     The impacts of shots: each hit is played once, whether the kept copy's or the server's.
/// </summary>
public sealed partial class KsPredictedSpawnSystem
{
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private KsImpactSurfaceSystem _impactSurfaceSystem = default!;
    [Dependency] private KsPendingDamageSystem _pendingDamageSystem = default!;

    /// <summary>
    ///     How far apart, in metres, a server hit and a hit the kept copy already played may be and still be shown
    ///         once: the same wall, or the grille and window on one tile, rather than a wall only this client has.
    /// </summary>
    private const float SameImpactDistance = 1f;

    /// <summary>
    ///     A kept copy plays each of its hits at once, unless the server's copy of the same shot played the shot's
    ///         impact before this one hit anything.
    /// </summary>
    public override bool ClaimImpact(EntityUid projectile, EntityUid target)
    {
        if (!_keptQuery.TryComp(projectile, out var keptComponent))
            return true;

        if (keptComponent.ServerImpactPlayed)
            return false;

        keptComponent.PlayedImpacts.Add((target, _transformSystem.GetMapCoordinates(projectile), GetReflections(projectile)));
        return true;
    }

    /// <summary>
    ///     The server's copy of a projectile hit something. Unless it is this player's own, nothing here predicted that
    ///         hit, and this is its impact.
    ///
    ///     For this player's own, the shot is found by its server copy, or by its spawn tick when that copy never
    ///         arrived. If its kept copy already played this hit (the same target, or close by), nothing plays. If the
    ///         kept copy has not hit anything yet, this plays and the kept copy plays none. A hit the kept copy never
    ///         made (the wall behind one only this client has, or any once the shot was released) plays as well.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnImpact(KsPredictedSpawnImpactEvent args)
    {
        TryGetEntity(args.Target, out var targetUid);

        // Sent as to anyone if this player has since become somebody else, but this client still keeps the shot.
        if (args.ToPredictingUser || !args.Released && IsOwnShot(args.Projectile))
        {
            var showImpact = ClaimServerImpact(args, targetUid, out var shotId);

            // The server's hit of this shot has been dealt: the state of its tick, applied before this was handed over,
            //      has its damage in it. What the kept copy's hit showed as pending for it no longer is.
            if (shotId != null && targetUid != null)
                _pendingDamageSystem.Resolve(targetUid.Value, shotId.Value);

            if (!showImpact)
                return;
        }

        // No sparks on flesh, which sprays blood instead.
        if (args.ImpactEffect is { } impactEffect && (targetUid == null || _impactSurfaceSystem.ShowsProjectileImpactEffect(targetUid.Value)))
            RaiseLocalEvent(new ImpactEffectEvent(impactEffect, args.Coordinates));

        if (targetUid != null && !TerminatingOrDeleted(targetUid.Value))
        {
            // Armour that soaked the hit plays its own sound instead of the hit's.
            if (!_impactSurfaceSystem.PlayImpact(targetUid.Value, GetCoordinates(args.Coordinates), args.Direction, args.RawDamage, args.Damage))
                _gunSystem.PlayImpactSound(targetUid.Value, args.Damage, args.SoundHit, args.ForceSound);
        }
    }

    /// <summary>
    ///     Whether the server's hit on this player's own shot still has to be shown here. If it is shown before the
    ///         shot's kept copy hit anything, the kept copy is muted.
    /// </summary>
    /// <param name="shotId">This client's id for the shot the hit is of, if it is one this client kept a copy of.</param>
    private bool ClaimServerImpact(KsPredictedSpawnImpactEvent args, EntityUid? targetUid, out int? shotId)
    {
        shotId = null;

        // A server copy that arrived since the last tick is matched first.
        if (_unpairedServerCopies.Count > 0)
            PairServerCopies();

        var impactCoordinates = _transformSystem.ToMapCoordinates(GetCoordinates(args.Coordinates));

        FindShot(args.Projectile, out var keptComponent, out var gone);

        // Never reached this client (spawned and spent within a tick): the unmatched shot of the same tick, if any.
        if (keptComponent == null && gone == null)
        {
            FindShotBySpawnTick(args.Prototype, args.SpawnTick, args.ShotOrdinal, impactCoordinates, out keptComponent, out gone);

            // It is this server copy's shot now, so another impact of the same tick and prototype (a shotgun's next pellet)
            //      takes a different one.
            if (keptComponent != null)
                keptComponent.ServerCopyNetEntity = args.Projectile;
            else if (gone != null)
                gone.ServerCopyNetEntity = args.Projectile;

            // The real shot is over, and nothing will ever say so of a server copy this client was never sent: a kept copy
            //      that missed what that hit flew on.
            if (keptComponent != null && !TryGetEntity(args.Projectile, out _))
                keptComponent.DeletionDeferred = true;
        }

        shotId = keptComponent?.ShotId ?? gone?.ShotId;

        // The server's copy went its own way before this hit, which the kept one had no part in.
        if (args.Released)
            return true;

        var playedImpacts = keptComponent?.PlayedImpacts ?? gone?.PlayedImpacts;
        if (playedImpacts == null)
            return true;

        foreach (var (playedTarget, playedCoordinates, playedReflections) in playedImpacts)
        {
            // Another leg of the shot: what this client saw hit was what the server's was reflected by, or the other way about.
            if (playedReflections != args.Reflections)
                continue;

            if (playedTarget == targetUid || DistanceOrMax(playedCoordinates, impactCoordinates) <= SameImpactDistance)
                return false;
        }

        if (keptComponent != null && playedImpacts.Count == 0)
            keptComponent.ServerImpactPlayed = true;

        return true;
    }

    private bool IsOwnShot(NetEntity serverNetEntity)
    {
        FindShot(serverNetEntity, out var keptComponent, out var gone);
        return keptComponent != null || gone != null;
    }

    private void FindShot(NetEntity serverNetEntity, out KsKeptPredictedSpawnComponent? keptComponent, out GoneShot? gone)
    {
        keptComponent = null;
        gone = null;

        var keptEnumerator = EntityQueryEnumerator<KsKeptPredictedSpawnComponent>();
        while (keptEnumerator.MoveNext(out var candidateComponent))
        {
            if (candidateComponent.ServerCopyNetEntity != serverNetEntity)
                continue;

            keptComponent = candidateComponent;
            return;
        }

        foreach (var candidate in _goneShots)
        {
            if (candidate.ServerCopyNetEntity != serverNetEntity)
                continue;

            gone = candidate;
            return;
        }
    }

    /// <summary>
    ///     The unmatched shot, live or gone, of a server copy this client was never sent: of that prototype and spawn tick, and
    ///         counted the same (<see cref="KsPredictedSpawnComponent.ShotOrdinal"/>), or failing that the nearest of those
    ///         gone. Never a live one counted otherwise: its own server copy is still to be matched to it.
    /// </summary>
    private void FindShotBySpawnTick(
        EntProtoId? prototype,
        GameTick spawnTick,
        int shotOrdinal,
        MapCoordinates coordinates,
        out KsKeptPredictedSpawnComponent? keptComponent,
        out GoneShot? gone)
    {
        keptComponent = null;
        gone = null;

        var keptEnumerator = EntityQueryEnumerator<KsKeptPredictedSpawnComponent, MetaDataComponent>();
        while (keptEnumerator.MoveNext(out var candidateComponent, out var metaDataComponent))
        {
            if (candidateComponent.ServerCopy != null ||
                candidateComponent.ServerCopyNetEntity != null ||
                candidateComponent.SpawnTick != spawnTick ||
                candidateComponent.ShotOrdinal != shotOrdinal ||
                metaDataComponent.EntityPrototype?.ID != prototype)
                continue;

            keptComponent = candidateComponent;
            return;
        }

        var bestDistance = float.PositiveInfinity;
        foreach (var candidate in _goneShots)
        {
            if (candidate.ServerCopyNetEntity != null ||
                candidate.SpawnTick != spawnTick ||
                candidate.Prototype != prototype)
                continue;

            var distance = candidate.ShotOrdinal == shotOrdinal ? -1f : DistanceOrMax(candidate.Coordinates, coordinates);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            gone = candidate;
        }
    }
}
