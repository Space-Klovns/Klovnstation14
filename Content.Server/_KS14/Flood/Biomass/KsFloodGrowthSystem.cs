using Content.Server._KS14.Flood.Hive;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Atmos;
using Content.Shared.Examine;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.GameStates;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Makes growths release carriers, give off gas and lay carpet.
/// </summary>
public sealed partial class KsFloodGrowthSystem : KsSharedFloodGrowthSystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodBiomassSystem _biomassSystem = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);
    private const float WarningJitterAmplitude = 2f;
    private const float WarningJitterFrequency = 5f;

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyForms = new();

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (GameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = GameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out var growthComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !_biomassSystem.IsSupported(uid))
                continue;

            Entity<KsFloodGrowthComponent> growth = (uid, growthComponent);
            UpdateAmmonia(growth);
            UpdateSpread(growth);
            UpdateSpawn(growth);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodGrowthComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextSpawn = GameTiming.CurTime + entity.Comp.SpawnInterval;
        entity.Comp.NextAmmonia = GameTiming.CurTime + entity.Comp.AmmoniaInterval;
        entity.Comp.NextSpread = GameTiming.CurTime + entity.Comp.SpreadInterval;
        Dirty(entity);
    }

    /// <summary>
    /// Keeps the countdown from modified clients of players who are not shown it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetStateAttempt(Entity<KsFloodGrowthComponent> entity, ref ComponentGetStateAttemptEvent args)
    {
        // There is no player when the state is for a replay, which records everything.
        if (args.Player is { } player)
            args.Cancelled = player.AttachedEntity is not { } viewerUid || !CanSeeTimer(viewerUid);
    }

    /// <summary>
    /// Sends the countdowns that were kept from a player until they took over a form or a ghost.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        if (!CanSeeTimer(args.Entity))
            return;

        var query = AllEntityQuery<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out var growthComponent))
        {
            Dirty(uid, growthComponent);
        }
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsFloodGrowthComponent> entity, ref ExaminedEvent args)
    {
        if (!CanSeeTimer(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodGrowthComponent), KsExaminePriority.State))
        {
            args.PushMarkup(entity.Comp.Hold switch
            {
                KsFloodSpawnHold.Offspring => Loc.GetString("ks-flood-hold-offspring"),
                KsFloodSpawnHold.Population => Loc.GetString("ks-flood-hold-population"),
                KsFloodSpawnHold.Crowded => Loc.GetString("ks-flood-hold-crowded"),
                _ => Loc.GetString("ks-flood-countdown", ("seconds", GetSecondsLeft(entity))),
            });
        }
    }

    private void UpdateAmmonia(Entity<KsFloodGrowthComponent> entity)
    {
        if (GameTiming.CurTime < entity.Comp.NextAmmonia)
            return;

        entity.Comp.NextAmmonia = GameTiming.CurTime + entity.Comp.AmmoniaInterval;
        ReleaseGas(entity, Gas.Ammonia, entity.Comp.AmmoniaMoles);
    }

    private void UpdateSpread(Entity<KsFloodGrowthComponent> entity)
    {
        if (GameTiming.CurTime < entity.Comp.NextSpread)
            return;

        entity.Comp.NextSpread = GameTiming.CurTime + entity.Comp.SpreadInterval;
        ReleaseGas(entity, Gas.NitrousOxide, entity.Comp.NitrousOxideMoles);
        if (!_carpetSystem.HasCarpetNearby(entity, entity.Comp.CarpetLimit, entity.Comp.CarpetRange))
            _carpetSystem.LayCarpetAround(entity, entity.Comp.SpreadTiles);
    }

    private void ReleaseGas(EntityUid uid, Gas gas, float moles)
        => _atmosphereSystem.GetTileMixture(uid, excite: true)?.AdjustMoles(gas, moles);

    private void UpdateSpawn(Entity<KsFloodGrowthComponent> entity)
    {
        if (GameTiming.CurTime < entity.Comp.NextSpawn - entity.Comp.WarningTime)
            return;

        entity.Comp.Offspring.RemoveAll(uid => TerminatingOrDeleted(uid) || _mobStateSystem.IsDead(uid));
        var hold = GetHold(entity);
        if (hold != KsFloodSpawnHold.None)
            Hold(entity, hold);
        else if (!entity.Comp.Warned)
            Warn(entity);
        else if (GameTiming.CurTime >= entity.Comp.NextSpawn)
            SpawnOffspring(entity);
    }

    private KsFloodSpawnHold GetHold(Entity<KsFloodGrowthComponent> entity)
    {
        if (entity.Comp.Offspring.Count >= entity.Comp.MaxOffspring)
            return KsFloodSpawnHold.Offspring;

        if (!_hiveSystem.CanSpawn(infectors: false))
            return KsFloodSpawnHold.Population;

        return IsCrowded(entity) ? KsFloodSpawnHold.Crowded : KsFloodSpawnHold.None;
    }

    private bool IsCrowded(Entity<KsFloodGrowthComponent> entity)
    {
        _nearbyForms.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.CrowdRange, _nearbyForms);
        var count = 0;
        foreach (var form in _nearbyForms)
        {
            if (!EntityManager.IsQueuedForDeletion(form) && _mobStateSystem.IsAlive(form) &&
                ++count >= entity.Comp.CrowdLimit)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Stops the displayed countdown. The networked deadline stays put, so that a long hold costs no updates.
    /// </summary>
    private void Hold(Entity<KsFloodGrowthComponent> entity, KsFloodSpawnHold hold)
    {
        if (entity.Comp.Hold == hold)
            return;

        if (entity.Comp.Warned)
            RemCompDeferred<JitteringComponent>(entity);

        entity.Comp.Hold = hold;
        entity.Comp.Warned = false;
        Dirty(entity);
    }

    private void Warn(Entity<KsFloodGrowthComponent> entity)
    {
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-warning"), entity);
        _jitteringSystem.AddJitter(entity, WarningJitterAmplitude, WarningJitterFrequency);
        entity.Comp.Hold = KsFloodSpawnHold.None;
        entity.Comp.Warned = true;
        entity.Comp.NextSpawn = GameTiming.CurTime + entity.Comp.WarningTime;
        Dirty(entity);
    }

    private void SpawnOffspring(Entity<KsFloodGrowthComponent> entity)
    {
        RemCompDeferred<JitteringComponent>(entity);
        entity.Comp.Warned = false;
        entity.Comp.NextSpawn = GameTiming.CurTime + entity.Comp.SpawnInterval;
        entity.Comp.Offspring.Add(SpawnAtPosition(entity.Comp.SpawnPrototype, Transform(entity).Coordinates));
        Dirty(entity);
    }
}
