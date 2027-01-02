using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     A value that eases to its target as a CSS transition does: over a fixed time, from what it showed when the target
///         changed. The first target is shown at once.
/// </summary>
/// <param name="lerp">The value a fraction of the way from the first to the second.</param>
/// <param name="ease">The timing function, from 0 to 1.</param>
/// <param name="seconds">How long a change takes.</param>
public struct KsTguiEased<T>(Func<T, T, float, T> lerp, Func<float, float> ease, float seconds) where T : struct, IEquatable<T>
{
    private T _from;
    private T _to;
    private float _elapsed;
    private bool _set;

    public readonly bool Running => _elapsed < seconds;

    public readonly T Displayed => Running ? lerp(_from, _to, ease(_elapsed / seconds)) : _to;

    /// <param name="target">What to show in the end.</param>
    /// <param name="animated">Whether to ease there rather than show it at once.</param>
    public void Set(T target, bool animated)
    {
        if (!_set || !animated)
        {
            _set = true;
            _from = _to = target;
            _elapsed = seconds;
            return;
        }

        if (target.Equals(_to))
            return;

        _from = Displayed;
        _to = target;
        _elapsed = 0f;
    }

    public void Advance(float frameSeconds)
    {
        if (Running)
            _elapsed = MathF.Min(seconds, _elapsed + frameSeconds);
    }
}

public static class KsTguiEased
{
    /// <summary>
    ///     CSS interpolates colours component by component, in sRGB.
    /// </summary>
    public static XColor LerpColor(XColor from, XColor to, float t)
    {
        return new XColor(from.R + (to.R - from.R) * t, from.G + (to.G - from.G) * t, from.B + (to.B - from.B) * t, from.A + (to.A - from.A) * t);
    }
}
