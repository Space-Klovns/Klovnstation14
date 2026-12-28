using System.Numerics;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Behaviors;

/// <summary>
///     Shared shape of the passive emission listeners (ELINT, RWR): sensors that
///         detect no grids by their own signature but read the active-emission
///         registry and file the EMITTING grid as a contact. The two differ only
///         in what they hear (ELINT: every cone it sits inside, sensitivity
///         scaled, self-blinded; RWR: only emissions illuminating its own grid,
///         never self-blinded); the detection they build and the signal-strength
///         measure they take must stay identical, or two listeners would disagree
///         about one emission. Abstract and never registered on its own, like
///         <see cref="KsLosSensorSystem"/> it extends.
/// </summary>
public abstract partial class KsEmissionListenerSystem : KsLosSensorSystem
{
    [Dependency] protected KsEmissionSystem Emissions = default!;

    /// <summary>
    ///     Where a sensor listens from, or false when it's nowhere a signal could reach it.
    /// </summary>
    protected bool TryGetListener(Entity<KsSensorComponent> sensor, out Listener listener)
    {
        listener = default;

        var xform = Transform(sensor);
        if (xform.MapID == MapId.Nullspace
            || xform.GridUid is not { } gridUid
            || !GridQuery.TryGetComponent(gridUid, out var grid)
            || !PhysicsQuery.TryGetComponent(gridUid, out var physics))
            return false;

        var (position, rotation) = XformSystem.GetWorldPositionRotation(gridUid);
        listener = new Listener(
            gridUid,
            xform.MapID,
            grid.LocalAABB,
            position,
            rotation,
            position + rotation.RotateVec(physics.LocalCenter),
            XformSystem.GetWorldPosition(xform));
        return true;
    }

    /// <summary>
    ///     A radar is heard when our grid is within that part of its cone's reach
    ///         AND has a clear line of sight from the emitter: a radar beam is
    ///         occluded by terrain, so a listener in the emitter's shadow is deaf to it.
    /// </summary>
    protected bool Hears(Listener listener, KsRadarEmission radar, float reachFraction)
    {
        return radar.MapId == listener.MapId
            && radar.Grid != listener.Grid
            && IsAnyPartVisible(listener.MapId, radar.Pos, radar.ConeReach * reachFraction, listener.Grid, listener.LocalBounds, listener.GridPosition, listener.GridRotation);
    }

    /// <summary>
    ///     A jammer is heard when our grid's centre of mass is inside that part of its slice, with NO
    ///         line of sight test: jamming is a loud broadband
    ///         emission that penetrates terrain, so it's heard through walls (a
    ///         deliberate asymmetry to radar).
    /// </summary>
    protected static bool Hears(Listener listener, KsJammerEmission jammer, float reachFraction)
    {
        return jammer.MapId == listener.MapId
            && jammer.Grid != listener.Grid
            && jammer.Contains(listener.CentreOfMass, jammer.Power * reachFraction);
    }

    protected KsSensorDetection BuildDetection(Listener listener, KsRadarEmission radar, Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? intel = null)
    {
        return BuildDetection(radar.Grid, intel, typeOverride: null,
            radar.Band, radar.Pattern, SignalStrength(listener.SensorPosition, radar.Pos, radar.ConeReach));
    }

    /// <summary>
    ///     Classified as a jammer return, not under the listener's own type, which would strip the
    ///         magenta jammer classification off a co-tracked contact.
    /// </summary>
    protected KsSensorDetection BuildDetection(Listener listener, KsJammerEmission jammer)
    {
        return BuildDetection(jammer.Grid, intel: null, typeOverride: KsSensorType.Jammer,
            jammer.Band, jammer.Pattern, SignalStrength(listener.SensorPosition, jammer.Pos, jammer.Power));
    }

    /// <summary>
    ///     Relative strength of a heard emission: how deep inside the emission's full
    ///         reach the listener sits (1 on top of the emitter, toward 0 at the
    ///         cone's edge). Floored just above 0 so a heard emission never reads as
    ///         nothing, and measured against the FULL reach rather than any
    ///         listener-specific scaled reach, so two different listeners agree
    ///         about the same emission.
    /// </summary>
    private static float SignalStrength(Vector2 listener, Vector2 emitter, float reach)
    {
        if (reach <= 0f)
            return 1f;

        return Math.Clamp(1f - (listener - emitter).Length() / reach, 0.05f, 1f);
    }

    /// <summary>
    ///     A located-emitter contact: the emitter grid at its accurate centre of mass, an
    ///         anonymous blip (Obscured => no name, no silhouette), filed under the
    ///         listener's own type (radar heard, <paramref name="typeOverride"/> null) or a
    ///         Jammer override, carrying the heard emission's band/pattern/strength as
    ///         identification intel.
    /// </summary>
    private KsSensorDetection BuildDetection(EntityUid emitterGrid, Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? intel, KsSensorType? typeOverride,
        ProtoId<KsEmitterBandPrototype>? band, KsEmissionPattern pattern, float signalStrength)
    {
        var bounds = new Box2();
        var center = Vector2.Zero;
        var isStatic = false;

        if (GridQuery.TryGetComponent(emitterGrid, out var grid))
            bounds = grid.LocalAABB;

        if (PhysicsQuery.TryGetComponent(emitterGrid, out var physics))
        {
            center = physics.LocalCenter;
            isStatic = physics.BodyType == BodyType.Static;
        }

        var (gridPos, gridRot) = XformSystem.GetWorldPositionRotation(emitterGrid);
        var com = gridPos + gridRot.RotateVec(center);

        return new KsSensorDetection(
            emitterGrid,
            com,
            gridRot,
            Vector2.Zero,
            isStatic,
            bounds,
            center,
            Name: null,
            Intel: intel,
            Obscured: true,
            TypeOverride: typeOverride,
            Band: band,
            Pattern: pattern,
            SignalStrength: signalStrength);
    }

    /// <summary>
    ///     A listening sensor and the grid it rides, in the world.
    /// </summary>
    protected readonly record struct Listener(
        EntityUid Grid,
        MapId MapId,
        Box2 LocalBounds,
        Vector2 GridPosition,
        Angle GridRotation,
        Vector2 CentreOfMass,
        Vector2 SensorPosition);
}
