using Content.Shared._KS14.Light;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Light;

/// <summary>
///     Animates pulsing lights (<see cref="KsPulsingLightComponent"/>): each frame, each one's energy is its own times
///         the pulse's factor now. A light that is out is left out. Its own energy is given back when it stops.
/// </summary>
public sealed partial class KsPulsingLightSystem : SharedKsPulsingLightSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private EntityQuery<PointLightComponent> _pointLightQuery = default!;

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsPulsingLightComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.WrittenEnergy != null && _pointLightQuery.TryComp(entity.Owner, out var pointLightComponent))
            _pointLightSystem.SetEnergy(entity.Owner, entity.Comp.BaseEnergy, pointLightComponent);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var now = _gameTiming.CurTime + _gameTiming.TickRemainder;
        var query = EntityQueryEnumerator<KsPulsingLightComponent, PointLightComponent>();
        while (query.MoveNext(out var uid, out var pulsingComponent, out var pointLightComponent))
        {
            if (!pointLightComponent.Enabled)
                continue;

            // Anything but what was written last came from the server: the light's own energy now.
            if (pulsingComponent.WrittenEnergy is not { } written || !MathHelper.CloseToPercent(written, pointLightComponent.Energy))
                pulsingComponent.BaseEnergy = pointLightComponent.Energy;

            var energy = pulsingComponent.BaseEnergy * pulsingComponent.Pulse.GetFactor(now);
            pulsingComponent.WrittenEnergy = energy;
            _pointLightSystem.SetEnergy(uid, energy, pointLightComponent);
        }
    }
}
