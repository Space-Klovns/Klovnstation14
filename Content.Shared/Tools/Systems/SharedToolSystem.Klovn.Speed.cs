using Content.Shared.Tools.Components;

namespace Content.Shared.Tools.Systems;

public abstract partial class SharedToolSystem
{
    /// <summary>
    ///     KS14: how long a use that takes <paramref name="baseDelay"/> takes with this tool: divided by its
    ///         <see cref="ToolComponent.SpeedModifier"/>, or no time at all if that is 0 or less.
    /// </summary>
    public static TimeSpan KsGetUseDelay(ToolComponent toolComponent, TimeSpan baseDelay)
    {
        return toolComponent.SpeedModifier <= 0f
            ? TimeSpan.Zero
            : baseDelay / toolComponent.SpeedModifier;
    }
}
