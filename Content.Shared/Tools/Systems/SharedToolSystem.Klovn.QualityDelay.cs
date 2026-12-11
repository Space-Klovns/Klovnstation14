using Content.Shared.Tools.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared.Tools.Systems;

public abstract partial class SharedToolSystem
{
    /// <summary>
    ///     KS14: the largest of the tool's <see cref="ToolComponent.KsQualityDelayMultipliers"/> among the qualities
    ///     this use needs, or 1.
    /// </summary>
    private static float GetKsQualityDelayMultiplier(ToolComponent toolComponent, IEnumerable<ProtoId<ToolQualityPrototype>> qualities)
    {
        var multiplier = 1f;
        if (toolComponent.KsQualityDelayMultipliers.Count == 0)
            return multiplier;

        foreach (var quality in qualities)
        {
            if (toolComponent.KsQualityDelayMultipliers.TryGetValue(quality, out var qualityMultiplier))
                multiplier = MathF.Max(multiplier, qualityMultiplier);
        }

        return multiplier;
    }
}
