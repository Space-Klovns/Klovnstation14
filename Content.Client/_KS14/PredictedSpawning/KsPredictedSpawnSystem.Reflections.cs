using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.Audio;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     Reflected shots. The kept copy flies on through a reflection, as the server's is turned the same way: each is shown
///         once, whichever copy got there first, and only where the two turn out to have parted does one give way.
/// </summary>
public sealed partial class KsPredictedSpawnSystem
{
    [Dependency] private ReflectSystem _reflectSystem = default!;
    [Dependency] private EntityQuery<KsPredictedSpawnComponent> _predictedSpawnQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;

    /// <summary>
    ///     How much further than where a kept copy was reflected, or hit something, the server's may get before it is decided
    ///         that it never will. The two are not in quite the same place, so where both are reflected they are a few ticks apart; undone
    ///         too soon, the kept copy would be turned round to one about to come its way.
    /// </summary>
    private static readonly TimeSpan ReflectionMargin = TimeSpan.FromSeconds(0.2);

    /// <summary>
    ///     The latest tick predicted for the first time, which is when the kept copies last moved. What they hit can be found
    ///         on a re-predicted tick, or while a state is applied, when the current tick is an earlier one.
    /// </summary>
    private GameTick _lastFirstTimeTick;

    /// <summary>
    ///     Reflections of kept copies found on a re-predicted tick, to show on the next one predicted for the first time: no
    ///         popup shows on another.
    /// </summary>
    private readonly List<(EntityUid ReflectorUid, SoundSpecifier? Sound)> _pendingReflections = new();

    private int GetReflections(EntityUid uid) => _predictedSpawnQuery.TryComp(uid, out var component) ? component.Reflections : 0;

    protected override void CountReflection(Entity<KsPredictedSpawnComponent> entity)
    {
        base.CountReflection(entity);

        if (_keptQuery.TryComp(entity.Owner, out var keptComponent))
            keptComponent.LastReflectedTick = _lastFirstTimeTick;
    }

    public override bool TryShareReflection(EntityUid projectileUid, EntityUid reflectorUid, SoundSpecifier? sound, out EntityUid? userUid)
    {
        userUid = null;
        if (!_keptQuery.TryComp(projectileUid, out var keptComponent))
            return false;

        if (!ClaimReflection(ref keptComponent.ShownReflections, GetReflections(projectileUid) + 1))
            return true;

        if (GameTiming.IsFirstTimePredicted && !GameTiming.ApplyingState)
            _reflectSystem.KsShowReflectedLocally(reflectorUid, sound);
        else
            _pendingReflections.Add((reflectorUid, sound));

        return true;
    }

    private void ShowPendingReflections()
    {
        foreach (var (reflectorUid, sound) in _pendingReflections)
        {
            _reflectSystem.KsShowReflectedLocally(reflectorUid, sound);
        }

        _pendingReflections.Clear();
    }

    /// <summary>
    ///     The server's copy of this player's shot was reflected: shown here if the kept copy's was not.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnReflected(KsPredictedSpawnReflectedEvent args)
    {
        if (_unpairedServerCopies.Count > 0)
            PairServerCopies();

        TryGetEntity(args.Reflector, out var reflectorUid);

        FindShot(args.Projectile, out var keptComponent, out var gone);
        if (keptComponent == null && gone == null)
        {
            var coordinates = reflectorUid is { } nearUid ? _transformSystem.GetMapCoordinates(nearUid) : default;
            FindShotBySpawnTick(args.Prototype, args.SpawnTick, args.ShotOrdinal, coordinates, out keptComponent, out gone);
        }

        if (keptComponent != null && !ClaimReflection(ref keptComponent.ShownReflections, args.Reflection) ||
            gone != null && !ClaimReflection(ref gone.ShownReflections, args.Reflection))
            return;

        if (reflectorUid is { } shownUid)
            _reflectSystem.KsShowReflectedLocally(shownUid, args.Sound);
    }

    /// <summary>
    ///     Whether a shot's <paramref name="reflection"/>-th reflection is still to be shown; it counts as shown after.
    /// </summary>
    private static bool ClaimReflection(ref int shownReflections, int reflection)
    {
        if (reflection <= shownReflections)
            return false;

        shownReflections = reflection;
        return true;
    }

    /// <summary>
    ///     Shows the server's copy, in place of this client's own, once it has been reflected where that was not: that flew on,
    ///         or hit what the server's was turned away by.
    /// </summary>
    private void TakeOverIfReflected(Entity<KsPredictedSpawnComponent> serverEntity)
    {
        // One yet to be matched is looked at again once it is.
        if (serverEntity.Comp.Reflections == 0 || !IsHiddenHere(serverEntity) || _unpairedServerCopies.Contains(serverEntity.Owner))
            return;

        var reflectionsHere = 0; // gone so long that it is forgotten, if it is neither of these
        var keptEnumerator = EntityQueryEnumerator<KsKeptPredictedSpawnComponent>();
        while (keptEnumerator.MoveNext(out var keptUid, out var keptComponent))
        {
            if (keptComponent.ServerCopy == serverEntity.Owner)
                reflectionsHere = GetReflections(keptUid);
        }

        FindShot(GetNetEntity(serverEntity.Owner), out _, out var gone);
        if (Math.Max(reflectionsHere, gone?.Reflections ?? 0) >= serverEntity.Comp.Reflections)
            return;

        TakeOver(serverEntity.Owner);
    }

    private void TakeOver(EntityUid serverUid)
    {
        EnsureComp<KsHiddenServerCopyComponent>(serverUid).TakenOver = true;
        ShowHidden(serverUid);
        DeleteKeptCopyOf(serverUid);
    }

    /// <summary>
    ///     Shows the server's copy of a reflected shot whose kept one is gone, and so cannot be put back on course: it hit
    ///         something the server's has flown well past, or after a reflection that only this client saw (its shooter, say).
    /// </summary>
    private void TakeOverFromGone()
    {
        foreach (var gone in _goneShots)
        {
            // Where the server's was reflected more often, TakeOverIfReflected has shown it already.
            if (gone.Reflections == 0 ||
                !TryGetEntity(gone.ServerCopyNetEntity, out var serverUid) ||
                !_predictedSpawnQuery.TryComp(serverUid, out var serverComponent) ||
                gone.Reflections < serverComponent.Reflections ||
                !IsHiddenHere((serverUid.Value, serverComponent)))
                continue;

            var partedTick = gone.Reflections == serverComponent.Reflections ? gone.GoneTick : gone.LastReflectedTick;
            if (IsWellPast(serverComponent, gone.SpawnTick, partedTick))
                TakeOver(serverUid.Value);
        }
    }

    /// <summary>
    ///     Shows a reflected server's copy that has gone unmatched for so long that there is no kept one to show instead.
    /// </summary>
    private void TakeOverUnpaired()
    {
        foreach (var serverUid in _unpairedServerCopies)
        {
            if (!_predictedSpawnQuery.TryComp(serverUid, out var serverComponent) ||
                serverComponent.Reflections == 0 ||
                GetFlownTicks(serverComponent) * GameTiming.TickPeriod <= UnpairedLifetime ||
                !IsHiddenHere((serverUid, serverComponent)))
                continue;

            TakeOver(serverUid);
        }
    }

    /// <summary>
    ///     Whether the server's copy has flown well past where this client's own was on <paramref name="keptTick"/>. By how long
    ///         each had flown, as the server may have taken the shot late.
    /// </summary>
    private bool IsWellPast(KsPredictedSpawnComponent serverComponent, GameTick keptSpawnTick, GameTick keptTick)
    {
        var keptFlownTicks = (int)keptTick.Value - (int)keptSpawnTick.Value;
        return (GetFlownTicks(serverComponent) - keptFlownTicks) * GameTiming.TickPeriod > ReflectionMargin;
    }

    /// <summary>
    ///     How many ticks the server's copy had flown as of its last state.
    /// </summary>
    private int GetFlownTicks(KsPredictedSpawnComponent serverComponent)
    {
        return (int)_clientGameTiming.LastRealTick.Value - (int)serverComponent.SpawnTick.Value;
    }

    /// <summary>
    ///     Turns a reflected kept copy by <paramref name="fraction"/> of the way to face as the server's does: the two may have
    ///         been turned away by different things, or differently. Until it is reflected it faces the way it was fired.
    /// </summary>
    private void TurnTowardsServerCopy(EntityUid keptUid, EntityUid serverUid, float fraction)
    {
        if (GetReflections(keptUid) == 0)
            return;

        var keptRotation = _transformSystem.GetWorldRotation(keptUid);
        var serverRotation = _transformSystem.GetWorldRotation(serverUid);
        if (!keptRotation.EqualsApprox(serverRotation))
            _transformSystem.SetWorldRotation(keptUid, Angle.Lerp(keptRotation, serverRotation, fraction));
    }

    /// <summary>
    ///     Undoes a kept copy's reflection if the server's copy is well past where it was, and was not reflected: only this
    ///         client saw it. It is again the shooter's, and faces the way the server's does.
    /// </summary>
    private bool TryUndoReflection(Entity<KsKeptPredictedSpawnComponent> entity, EntityUid serverUid)
    {
        if (!_predictedSpawnQuery.TryComp(entity.Owner, out var keptSpawnComponent) ||
            !_predictedSpawnQuery.TryComp(serverUid, out var serverComponent) ||
            keptSpawnComponent.Reflections < serverComponent.Reflections ||
            !IsWellPast(serverComponent, entity.Comp.SpawnTick, entity.Comp.LastReflectedTick))
            return false;

        keptSpawnComponent.Reflections = serverComponent.Reflections;
        entity.Comp.ShownReflections = Math.Min(entity.Comp.ShownReflections, serverComponent.Reflections);

        // Not lerped: it is put straight there, too far to be lerped, and what a lerp of its rotation alone renders would stay.
        var parentRotation = _transformSystem.GetWorldRotation(Transform(entity.Owner).ParentUid);
        _transformSystem.SetLocalRotationNoLerp(entity.Owner, _transformSystem.GetWorldRotation(serverUid) - parentRotation);

        if (_projectileQuery.TryComp(entity.Owner, out var keptProjectileComponent) &&
            _projectileQuery.TryComp(serverUid, out var serverProjectileComponent))
        {
            keptProjectileComponent.Shooter = serverProjectileComponent.Shooter;
            keptProjectileComponent.Weapon = serverProjectileComponent.Weapon;
            keptProjectileComponent.KsReflector = serverProjectileComponent.KsReflector;
            keptProjectileComponent.KsReflectedGun = serverProjectileComponent.KsReflectedGun;
            keptProjectileComponent.KsReflectedAt = null;
        }

        return true;
    }
}
