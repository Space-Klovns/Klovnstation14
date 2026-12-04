using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.NPC.Systems;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Audio;
using Content.Shared.Destructible;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Standing;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     What crossing a tripwire's beam does: a klaxon, a disturbance the garrison hears, and the bus lights around the
///         post turned red until the alarm ends. A mob that lies down crosses under the beam; the garrison, whatever the
///         post says is exempt, crosses freely. Shooting or smashing the post sets it off too, as it dies.
/// </summary>
public sealed partial class KsTripwireSystem : SharedKsTripwireSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSoundSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedNpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private EntityQuery<KsAlarmLitComponent> _alarmLitQuery = default!;
    [Dependency] private EntityQuery<PointLightComponent> _pointLightQuery = default!;

    private readonly HashSet<Entity<KsPowerBusLoadComponent>> _busLoads = new();

    [SubscribeLocalEvent]
    private void OnStartCollide(Entity<KsTripwireComponent> entity, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != KsTripwireComponent.BeamFixtureId
            || IsAlarming(entity.Owner)
            || !IsArmed(entity)
            || !HasComp<MobStateComponent>(args.OtherEntity)
            || !_mobStateSystem.IsAlive(args.OtherEntity)
            // Crawling under the beam.
            || _standingStateSystem.IsDown(args.OtherEntity)
            || _npcFactionSystem.IsMemberOfAny(args.OtherEntity, entity.Comp.ExemptFactions))
        {
            return;
        }

        Trip(entity, args.OtherEntity);
    }

    [SubscribeLocalEvent]
    private void OnDestruction(EntityUid uid, KsTripwireComponent component, DestructionEventArgs args)
    {
        // A by-value class event, so it has no Entity<T> handler (RA0054).
        // Tampering by force is loud; cutting is the quiet way. The post is going, so it only rings once: there is no
        //      post left to hold the lights red or the klaxon going.
        if (!IsAlarming(uid))
            Ring((uid, component), tripper: null);
    }

    [SubscribeLocalEvent]
    private void OnAlarmingShutdown(Entity<KsTripwireAlarmingComponent> entity, ref ComponentShutdown args)
    {
        foreach (var lightUid in entity.Comp.ReddenedLights)
        {
            ReleaseLight(lightUid, entity.Owner);
        }

        entity.Comp.ReddenedLights.Clear();

        if (!Terminating(entity.Owner))
            _ambientSoundSystem.SetAmbience(entity.Owner, false);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsTripwireAlarmingComponent>();
        while (query.MoveNext(out var uid, out var alarmingComponent))
        {
            if (alarmingComponent.LifeStage == ComponentLifeStage.Running && _gameTiming.CurTime >= alarmingComponent.AlarmEnd)
                RemCompDeferred<KsTripwireAlarmingComponent>(uid);
        }
    }

    private bool IsAlarming(EntityUid uid)
    {
        return TryComp<KsTripwireAlarmingComponent>(uid, out var alarmingComponent)
               && alarmingComponent.LifeStage <= ComponentLifeStage.Running;
    }

    /// <summary>
    ///     The noise of an alarm: the klaxon, and a disturbance at the tripper (else the post) for the NPCs to hear.
    /// </summary>
    private void Ring(Entity<KsTripwireComponent> entity, EntityUid? tripper)
    {
        _audioSystem.PlayPvs(entity.Comp.TripSound, entity.Owner);

        var coordinates = Transform(tripper ?? entity.Owner).Coordinates;
        _npcSensorSystem.DoDisturbance(coordinates, entity.Comp.DisturbanceRange, source: entity.Owner);
    }

    private void Trip(Entity<KsTripwireComponent> entity, EntityUid tripper)
    {
        var alarmingComponent = EnsureComp<KsTripwireAlarmingComponent>(entity.Owner);
        alarmingComponent.AlarmEnd = _gameTiming.CurTime + entity.Comp.AlarmDuration;

        _ambientSoundSystem.SetAmbience(entity.Owner, true);
        Ring(entity, tripper);

        _busLoads.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity.Owner).Coordinates, entity.Comp.LightRange, _busLoads);
        foreach (var busLoad in _busLoads)
        {
            if (!_pointLightQuery.TryComp(busLoad.Owner, out var pointLightComponent))
                continue;

            var alarmLitComponent = _alarmLitQuery.CompOrNull(busLoad.Owner);
            if (alarmLitComponent == null)
            {
                alarmLitComponent = AddComp<KsAlarmLitComponent>(busLoad.Owner);
                alarmLitComponent.OriginalColor = pointLightComponent.Color;
                alarmLitComponent.OriginalEnergy = pointLightComponent.Energy;
            }

            alarmLitComponent.Alarms.Add(entity.Owner);
            alarmingComponent.ReddenedLights.Add(busLoad.Owner);
            _pointLightSystem.SetColor(busLoad.Owner, entity.Comp.AlarmColor, pointLightComponent);
            _pointLightSystem.SetEnergy(busLoad.Owner, alarmLitComponent.OriginalEnergy * entity.Comp.AlarmEnergyFactor, pointLightComponent);
        }
    }

    /// <summary>
    ///     Lets the light go from this alarm; the last alarm to let go gives it its colour and energy back.
    /// </summary>
    private void ReleaseLight(EntityUid lightUid, EntityUid alarmUid)
    {
        if (TerminatingOrDeleted(lightUid) || !_alarmLitQuery.TryComp(lightUid, out var alarmLitComponent))
            return;

        alarmLitComponent.Alarms.Remove(alarmUid);
        if (alarmLitComponent.Alarms.Count != 0)
            return;

        if (_pointLightQuery.TryComp(lightUid, out var pointLightComponent))
        {
            _pointLightSystem.SetColor(lightUid, alarmLitComponent.OriginalColor, pointLightComponent);
            _pointLightSystem.SetEnergy(lightUid, alarmLitComponent.OriginalEnergy, pointLightComponent);
        }

        RemComp<KsAlarmLitComponent>(lightUid);
    }
}
