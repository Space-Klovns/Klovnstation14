using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Fluidmos.Vapor;

/// <summary>
///     The haze over one tile as clients are sent it: a color and how thick it is, each in <see cref="Levels"/> steps. None
///         at all is the default value, which costs a byte on the wire.
/// </summary>
[Serializable, NetSerializable]
public readonly struct KsVaporHazeTile : IEquatable<KsVaporHazeTile>
{
    /// <summary>
    ///     Steps of thickness and of each color channel above none. The client smooths them out over the tiles and in time.
    /// </summary>
    public const int Levels = 15;

    /// <summary>
    ///     How many steps a value has to move to be sent again. More than the half at which it rounds to the next one, or a
    ///         value hovering there would be sent for as long as it does.
    /// </summary>
    private const float ChangeSteps = 0.75f;

    private const int BitsEach = 4;

    /// <summary>
    ///     From the low bits up: thickness, red, green, blue.
    /// </summary>
    private readonly ushort _packed;

    private KsVaporHazeTile(int thickness, int red, int green, int blue)
    {
        _packed = (ushort)(thickness | red << BitsEach | green << 2 * BitsEach | blue << 3 * BitsEach);
    }

    /// <summary>
    ///     From 0, none, to <see cref="Levels"/>.
    /// </summary>
    public int Thickness => Level(0);

    public bool IsClear => _packed == 0;

    /// <summary>
    ///     Red, green and blue as sRGB, and the thickness, each from 0 to 1.
    /// </summary>
    public Vector4 ToVector()
    {
        return new Vector4(Level(1), Level(2), Level(3), Level(0)) / Levels;
    }

    /// <summary>
    ///     What this tile's haze becomes, which is itself while the difference is too small to send. However thin, it is at
    ///         least one step: whoever has none to show uses the default value.
    /// </summary>
    /// <param name="color">Its alpha is not looked at.</param>
    /// <param name="thickness">From 0 to 1.</param>
    public KsVaporHazeTile ChangeTo(Color color, float thickness)
    {
        var thicknessLevel = Math.Max(Step(Thickness, thickness), 1);
        return IsClear
            ? new KsVaporHazeTile(thicknessLevel, Round(color.R), Round(color.G), Round(color.B))
            : new KsVaporHazeTile(thicknessLevel, Step(Level(1), color.R), Step(Level(2), color.G), Step(Level(3), color.B));
    }

    private int Level(int index)
    {
        return _packed >> index * BitsEach & Levels;
    }

    private static int Step(int level, float value)
    {
        return MathF.Abs(value * Levels - level) < ChangeSteps ? level : Round(value);
    }

    private static int Round(float value)
    {
        return (int)MathF.Round(Math.Clamp(value, 0f, 1f) * Levels);
    }

    public bool Equals(KsVaporHazeTile other)
    {
        return _packed == other._packed;
    }

    public override bool Equals(object? obj)
    {
        return obj is KsVaporHazeTile other && Equals(other);
    }

    public override int GetHashCode()
    {
        return _packed;
    }
}
