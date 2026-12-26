using Content.Server.Movement.Components;
using Content.Shared.Movement.Components;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Projectiles;

public sealed partial class LagCompProjectileSystem
{
    // The least the search assumes a mob could have moved per second of the lag window: base sprint speed (see
    //      MovementSpeedModifierComponent.DefaultBaseSprintSpeed). Not lower even when every mob is slow now, since a mob
    //      slowed by the hit that's being compensated for was still moving at full speed during the window.
    private const float MinCompensationSpeed = MovementSpeedModifierComponent.DefaultBaseSprintSpeed;

    /// <summary>
    ///     The two fastest compensated mobs on each map, found once per tick rather than once per projectile: a burst of
    ///         fire or a room full of shooters would otherwise go over every mob for every shot.
    /// </summary>
    private readonly Dictionary<MapId, MapSpeeds> _mapSpeeds = new();

    private GameTick _mapSpeedsTick = GameTick.Zero;

    private record struct MapSpeeds(EntityUid FastestUid, float FastestSpeed, float SecondSpeed);

    /// <summary>
    /// The fastest any compensated mob on <paramref name="mapId"/>, other than the shooter, can currently move, and at
    /// least <see cref="MinCompensationSpeed"/>: the furthest a target can have got from where the shooter saw it, per
    /// second of lag. Bounds the search for targets, so a mob sped up past base sprint speed is still found.
    /// </summary>
    public float GetMaxCompensationSpeed(MapId mapId, EntityUid shooterUid)
    {
        RefreshMapSpeeds();

        if (!_mapSpeeds.TryGetValue(mapId, out var mapSpeeds))
            return MinCompensationSpeed;

        // The shooter is left out, so if it is the fastest, the next fastest counts
        var maxSpeed = mapSpeeds.FastestUid == shooterUid ? mapSpeeds.SecondSpeed : mapSpeeds.FastestSpeed;
        return MathF.Max(MinCompensationSpeed, maxSpeed);
    }

    private void RefreshMapSpeeds()
    {
        if (_mapSpeedsTick == _timing.CurTick)
            return;

        _mapSpeedsTick = _timing.CurTick;
        _mapSpeeds.Clear();

        var enumerator = EntityQueryEnumerator<LagCompensationComponent, MovementSpeedModifierComponent, TransformComponent>();
        while (enumerator.MoveNext(out var uid, out _, out var speedModifierComponent, out var transformComponent))
        {
            var speed = MathF.Max(speedModifierComponent.CurrentSprintSpeed, speedModifierComponent.CurrentWalkSpeed);
            var mapSpeeds = _mapSpeeds.GetValueOrDefault(transformComponent.MapID);

            if (speed > mapSpeeds.FastestSpeed)
                mapSpeeds = new MapSpeeds(uid, speed, mapSpeeds.FastestSpeed);
            else if (speed > mapSpeeds.SecondSpeed)
                mapSpeeds.SecondSpeed = speed;

            _mapSpeeds[transformComponent.MapID] = mapSpeeds;
        }
    }
}
