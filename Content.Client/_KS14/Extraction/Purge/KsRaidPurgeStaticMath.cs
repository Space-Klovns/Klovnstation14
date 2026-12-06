using Content.Shared._KS14.Extraction.Purge;

namespace Content.Client._KS14.Extraction.Purge;

/// <summary>
///     The purge's screen static as a pure function of time: how it fades between strengths, and how it vibrates.
///         Nothing is kept, so a moved end time changes it at once and it needs no per-frame state.
/// </summary>
public static class KsRaidPurgeStaticMath
{
    /// <summary>
    ///     How many times a second the fast part of the vibration picks a new value; it is blended between, so the
    ///         alpha shivers rather than strobes.
    /// </summary>
    private const float FastRate = 18f;

    /// <summary>
    ///     The strength <paramref name="elapsed"/> into a change from <paramref name="previous"/> to
    ///         <paramref name="target"/>, moving in a straight line over <paramref name="fadeTime"/>.
    /// </summary>
    public static float Fade(float previous, float target, TimeSpan elapsed, TimeSpan fadeTime)
    {
        if (fadeTime <= TimeSpan.Zero || elapsed >= fadeTime)
            return target;

        if (elapsed <= TimeSpan.Zero)
            return previous;

        return previous + (target - previous) * (float) (elapsed / fadeTime);
    }

    /// <summary>
    ///     The static of the lead-up with <paramref name="remaining"/> left: each stage fades in from the one before
    ///         it, and past the end the last fades out. <paramref name="stages"/> are longest first, as a loaded sequence's.
    /// </summary>
    public static float StageStrength(IReadOnlyList<KsRaidPurgeStage> stages, TimeSpan fadeTime, TimeSpan remaining)
    {
        if (stages.Count == 0)
            return 0f;

        if (remaining <= TimeSpan.Zero)
            return Fade(stages[^1].StaticIntensity, 0f, -remaining, fadeTime);

        var index = -1;
        for (var stage = 0; stage < stages.Count && remaining <= stages[stage].Remaining; stage++)
        {
            index = stage;
        }

        if (index < 0)
            return 0f;

        var previous = index > 0 ? stages[index - 1].StaticIntensity : 0f;
        return Fade(previous, stages[index].StaticIntensity, stages[index].Remaining - remaining, fadeTime);
    }

    /// <summary>
    ///     The factor, within 1 ± <paramref name="jitter"/>, the static's alpha is multiplied by at
    ///         <paramref name="time"/>: two slow incommensurate waves and a smoothed random flutter. The same time
    ///         gives the same factor.
    /// </summary>
    public static float JitterFactor(TimeSpan time, float jitter)
    {
        var seconds = (float) time.TotalSeconds;
        var slow = 0.4f * MathF.Sin(seconds * 2f * MathF.PI * 0.73f);
        var medium = 0.3f * MathF.Sin(seconds * 2f * MathF.PI * 2.11f + 1.3f);
        var fast = 0.3f * SmoothNoise(seconds * FastRate);
        return 1f + jitter * Math.Clamp(slow + medium + fast, -1f, 1f);
    }

    /// <summary>
    ///     Random between -1 and 1 at each whole <paramref name="position"/>, eased between them.
    /// </summary>
    private static float SmoothNoise(float position)
    {
        var cell = MathF.Floor(position);
        var along = position - cell;
        var eased = along * along * (3f - 2f * along);
        return Lerp(Hash(cell), Hash(cell + 1f), eased);
    }

    private static float Lerp(float from, float to, float amount)
    {
        return from + (to - from) * amount;
    }

    private static float Hash(float cell)
    {
        var value = MathF.Sin(cell * 12.9898f) * 43758.5453f;
        return (value - MathF.Floor(value)) * 2f - 1f;
    }
}
