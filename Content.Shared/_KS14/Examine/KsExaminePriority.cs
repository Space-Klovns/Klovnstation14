using Content.Shared.Examine;

namespace Content.Shared._KS14.Examine;

/// <summary>
///     Where fork examine lines go. The examine text sorts its lines by priority, highest first, and lines of one
///         priority by their own text, so without a band a line's place depends on how it is spelled. Upstream's
///         lines sit at 0 (health -1, item size -2, damage condition -99), so these bands put fork lines above them.
/// </summary>
/// <seealso cref="KsExamineExtensions.PushKsGroup"/>
public static class KsExaminePriority
{
    /// <summary>On or off, loaded, linked: what the player wants to know first.</summary>
    public const int State = 10;

    /// <summary>Fixed special properties: a bane, being lava-proof.</summary>
    public const int Property = 5;

    /// <summary>How to use or build the thing.</summary>
    public const int Hint = 1;
}

public static class KsExamineExtensions
{
    /// <summary>
    ///     Starts a group of examine lines in one of the <see cref="KsExaminePriority"/> bands, named for the component
    ///         pushing it (<c>nameof(TheComponent)</c>), so its lines stay together and in order. Wrap it in a
    ///         <c>using</c> block.
    /// </summary>
    public static ExaminedEvent.ExamineGroupDisposable PushKsGroup(this ExaminedEvent args, string group, int priority)
    {
        return args.PushGroup(group, priority);
    }
}
