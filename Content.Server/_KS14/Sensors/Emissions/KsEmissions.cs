using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Emissions;

/// <summary>One active radar emission this tick: an emitting, operational radar.</summary>
/// <param name="ConeReach">ConeRangeFactor * MaxRange: how far the cone (and thus ELINT audibility) reaches.</param>
/// <param name="MaxRange">The radar's own detection range, reported by ELINT as EMITTER RANGE.</param>
/// <param name="BurnThroughFactor">This radar's jam resistance: it burns through a jammer of power P within P * this.</param>
/// <param name="Band">The set's frequency band, identification intel revealed by ELINT.</param>
/// <param name="Pattern">The set's emission pattern over time, alongside <paramref name="Band"/>.</param>
public readonly record struct KsRadarEmission(
    EntityUid Sensor,
    EntityUid Grid,
    MapId MapId,
    Vector2 Pos,
    float ConeReach,
    float MaxRange,
    float BurnThroughFactor,
    ProtoId<KsEmitterBandPrototype>? Band,
    KsEmissionPattern Pattern);

/// <summary>One active jamming emission this tick: an operational jammer.</summary>
/// <param name="Facing">Mount world rotation in radians (the pie slice's centre bearing).</param>
/// <param name="HalfAngle">Half the slice's angular width, in radians.</param>
/// <param name="Power">Jamming power: the slice reach AND the base of the burn-through range.</param>
/// <param name="Band">The jammer's frequency band, identification intel revealed by ELINT.</param>
/// <param name="Pattern">The jammer's emission pattern over time, alongside <paramref name="Band"/>.</param>
public readonly record struct KsJammerEmission(
    EntityUid Jammer,
    EntityUid Grid,
    MapId MapId,
    Vector2 Pos,
    double Facing,
    double HalfAngle,
    float Power,
    ProtoId<KsEmitterBandPrototype>? Band,
    KsEmissionPattern Pattern)
{
    /// <summary>
    ///     Whether <paramref name="point"/> lies inside this slice out to
    ///         <paramref name="reach"/> (range and arc, no line of sight). Used both to
    ///         jam a radar ship (reach = Power) and, with a shorter reach, for ELINT
    ///         to hear the jammer (reach = Power * (1 - IgnoreFraction)).
    /// </summary>
    public bool Contains(Vector2 point, float reach)
    {
        var delta = point - Pos;
        if (delta.LengthSquared() > reach * reach)
            return false;

        var d = Math.Atan2(delta.Y, delta.X) - Facing;
        while (d > Math.PI)
            d -= 2.0 * Math.PI;
        while (d < -Math.PI)
            d += 2.0 * Math.PI;

        return Math.Abs(d) <= HalfAngle;
    }
}

/// <summary>Which jammer is jamming a given radar, for its home-on-jam return.</summary>
public readonly record struct KsJamState(EntityUid Jammer, EntityUid JammerGrid);
