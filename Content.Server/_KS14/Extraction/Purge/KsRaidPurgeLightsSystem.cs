using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Light;
using Content.Shared._KS14.Extraction.Purge;
using Content.Shared._KS14.Power.Bus;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Purge;

/// <summary>
///     Gives a raid map's bus lights the look of the purge stage it is in (<see cref="KsRaidPurgeStageLights"/>): held
///         in a colour as an alarm holds them (<see cref="KsAlarmLightSystem"/>), and pulsing (the client animates it).
///         Each tick it only works out the stage from the clock, one comparison per raid map; the lights are walked once
///         when the stage changes. The stage follows the time left, so a moved end puts the lights in the stage of the
///         new time at once, back to their own look if that is before every stage.
/// </summary>
public sealed partial class KsRaidPurgeLightsSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsAlarmLightSystem _alarmLightSystem = default!;
    [Dependency] private KsPulsingLightSystem _pulsingLightSystem = default!;
    [Dependency] private EntityQuery<KsRaidPurgeLightingComponent> _lightingQuery = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsRaidPurgeClockComponent>();
        while (query.MoveNext(out var mapUid, out var clockComponent))
        {
            if (!_lightingQuery.TryComp(mapUid, out var lightingComponent))
            {
                lightingComponent = AddComp<KsRaidPurgeLightingComponent>(mapUid);
                lightingComponent.Sequence = ProtoMan.Index(clockComponent.Sequence);
            }

            var sequence = lightingComponent.Sequence;
            var stage = sequence.GetStage(clockComponent.EndTime - now);

            if (lightingComponent.Stage == stage)
                continue;

            lightingComponent.Stage = stage;
            ApplyLook((mapUid, lightingComponent), stage >= 0 ? sequence.Stages[stage].Lights : null);
        }
    }

    private void ApplyLook(Entity<KsRaidPurgeLightingComponent> map, KsRaidPurgeStageLights? lights)
    {
        if (lights == null || lights.Color == null && lights.Pulse == null)
        {
            ReleaseAll(map);
            return;
        }

        var busLightQuery = EntityQueryEnumerator<KsPowerBusLoadComponent, PointLightComponent>();
        while (busLightQuery.MoveNext(out var lightUid, out var busLoadComponent, out _))
        {
            if (busLoadComponent.BusMap != map.Owner)
                continue;

            map.Comp.Lights.Add(lightUid);
            if (lights.Color is { } color)
                _alarmLightSystem.Hold(lightUid, map.Owner, new KsAlarmLightLook(color, lights.EnergyFactor));
            else
                _alarmLightSystem.Release(lightUid, map.Owner);

            _pulsingLightSystem.SetPulse(lightUid, lights.Pulse);
        }
    }

    private void ReleaseAll(Entity<KsRaidPurgeLightingComponent> map)
    {
        foreach (var lightUid in map.Comp.Lights)
        {
            if (TerminatingOrDeleted(lightUid))
                continue;

            _alarmLightSystem.Release(lightUid, map.Owner);
            _pulsingLightSystem.SetPulse(lightUid, null);
        }

        map.Comp.Lights.Clear();
    }
}
