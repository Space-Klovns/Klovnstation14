using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Makes growths release carriers and lay carpet.
/// </summary>
public sealed partial class KsFloodGrowthSystem : KsSharedFloodGrowthSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    // The hold check asks the physics world and counts every form, so it is not made every tick.
    private static readonly TimeSpan HoldCheckInterval = TimeSpan.FromSeconds(0.5);

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyForms = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out var growthComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            Entity<KsFloodGrowthComponent> growth = (uid, growthComponent);
            UpdateCarpet(growth);
            UpdateSpawn(growth);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodGrowthComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.NextSpawn = GameTiming.CurTime + entity.Comp.SpawnInterval;
        entity.Comp.NextLay = GameTiming.CurTime + entity.Comp.CarpetLaying.Interval;
        Dirty(entity);
    }

    private void UpdateCarpet(Entity<KsFloodGrowthComponent> entity)
    {
        if (GameTiming.CurTime < entity.Comp.NextLay)
            return;

        entity.Comp.NextLay = GameTiming.CurTime + entity.Comp.CarpetLaying.Interval;
        _carpetSystem.TryLayCarpet(entity, entity.Comp.CarpetLaying);
    }

    private void UpdateSpawn(Entity<KsFloodGrowthComponent> entity)
    {
        var now = GameTiming.CurTime;
        var warningStart = entity.Comp.NextSpawn - entity.Comp.WarningTime;
        // A warning or a carrier that is due does not wait for the next check, but never comes without one.
        var due = entity.Comp.Warned
            ? now >= entity.Comp.NextSpawn
            : entity.Comp.Hold == KsFloodSpawnHold.None && now >= warningStart;
        if (!due && now < entity.Comp.NextHoldCheck)
            return;

        entity.Comp.NextHoldCheck = now + HoldCheckInterval;
        entity.Comp.Offspring.RemoveAll(uid => TerminatingOrDeleted(uid) || _mobStateSystem.IsDead(uid));
        var hold = GetHold(entity);
        if (hold != KsFloodSpawnHold.None || now < warningStart)
            SetHold(entity, hold);
        else if (!entity.Comp.Warned)
            Warn(entity);
        else if (now >= entity.Comp.NextSpawn)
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
            if (_formSystem.IsLiving(form) &&
                ++count >= entity.Comp.CrowdLimit)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Stops the displayed countdown, or shows it again. The networked deadline stays put, so that a long hold costs no
    /// updates, and a hold that lifts before the warning is due leaves the next carrier where it was.
    /// </summary>
    private void SetHold(Entity<KsFloodGrowthComponent> entity, KsFloodSpawnHold hold)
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
        _audioSystem.PlayPvs(entity.Comp.WarningSound, entity);
        _jitteringSystem.AddJitter(entity, entity.Comp.WarningJitterAmplitude, entity.Comp.WarningJitterFrequency);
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
        var offspringUid = SpawnAtPosition(entity.Comp.SpawnPrototype, Transform(entity).Coordinates);
        entity.Comp.Offspring.Add(offspringUid);
        _audioSystem.PlayPvs(entity.Comp.SpawnSound, offspringUid);
        Dirty(entity);
    }
}
