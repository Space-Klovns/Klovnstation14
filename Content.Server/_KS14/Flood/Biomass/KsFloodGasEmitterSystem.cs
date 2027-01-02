using Content.Server.Atmos.EntitySystems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Releases the gases of gas emitters.
/// </summary>
public sealed partial class KsFloodGasEmitterSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodGasEmitterComponent>();
        while (query.MoveNext(out var uid, out var emitterComponent))
        {
            if (!EntityManager.IsQueuedForDeletion(uid))
                Emit((uid, emitterComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodGasEmitterComponent> entity, ref MapInitEvent args)
    {
        foreach (var emission in entity.Comp.Emissions)
        {
            emission.Next = _gameTiming.CurTime + emission.Interval;
        }
    }

    // [AutoPausedField] only reaches a component's own fields.
    [SubscribeLocalEvent]
    private void OnUnpaused(Entity<KsFloodGasEmitterComponent> entity, ref EntityUnpausedEvent args)
    {
        foreach (var emission in entity.Comp.Emissions)
        {
            emission.Next += args.PausedTime;
        }
    }

    private void Emit(Entity<KsFloodGasEmitterComponent> entity)
    {
        foreach (var emission in entity.Comp.Emissions)
        {
            if (_gameTiming.CurTime < emission.Next)
                continue;

            emission.Next = _gameTiming.CurTime + emission.Interval;
            if (_atmosphereSystem.GetTileMixture(entity.Owner) is not { } mixture || mixture.Pressure >= entity.Comp.MaxPressure)
                continue;

            // Only a tile that is given gas has to be simulated again.
            _atmosphereSystem.GetTileMixture(entity.Owner, excite: true);
            mixture.AdjustMoles(emission.Gas, emission.Moles);
        }
    }
}
