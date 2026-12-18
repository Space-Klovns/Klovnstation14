using System;
using System.Collections.Generic;
using System.Linq;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Minigames.Modifiers;

/// <summary>
///     The shared rules for modifiers, used by the server's validation and the client's enabled/disabled state so the
///         two never disagree. Random is identified by <see cref="KsMinigameModifierPrototype.PicksRandom"/>, not by a
///         hard-coded id, so a private module can add its own.
/// </summary>
public static class KsMinigameModifierRules
{
    public static bool IsOffered(KsMinigameModifierPrototype modifier, ProtoId<KsMinigamePrototype> type)
        => modifier.Minigames.Contains(type);

    /// <summary>The modifiers a minigame type offers, in the order the host sees them (Order, then id).</summary>
    public static List<KsMinigameModifierPrototype> GetOffered(IPrototypeManager prototypes, ProtoId<KsMinigamePrototype> type)
        => prototypes.EnumeratePrototypes<KsMinigameModifierPrototype>()
            .Where(modifier => IsOffered(modifier, type))
            .OrderBy(modifier => modifier.Order)
            .ThenBy(modifier => modifier.ID, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    ///     The first selected modifier id the candidate may not be combined with, or null when it is selectable: one that
    ///         lists the candidate or the candidate lists, a selected Random when the candidate is not exempt, or, when
    ///         the candidate is itself Random, the first selected non-exempt modifier.
    /// </summary>
    public static ProtoId<KsMinigameModifierPrototype>? FindConflict(
        KsMinigameModifierPrototype candidate,
        IReadOnlyDictionary<ProtoId<KsMinigameModifierPrototype>, float> selected,
        IPrototypeManager prototypes)
    {
        foreach (var (id, _) in selected)
        {
            var other = prototypes.Index(id);
            if (candidate.Conflicts.Contains(id) || other.Conflicts.Contains(candidate.ID))
                return id;
        }

        if (!candidate.RandomExempt)
        {
            foreach (var (id, _) in selected)
            {
                if (prototypes.Index(id).PicksRandom)
                    return id;
            }
        }

        if (candidate.PicksRandom)
        {
            foreach (var (id, _) in selected)
            {
                if (!prototypes.Index(id).RandomExempt)
                    return id;
            }
        }

        return null;
    }

    /// <summary>Clamps a client-sent value to the slider, then snaps it to a step; NaN and infinity become the default.</summary>
    public static float Snap(KsMinigameModifierSlider? slider, float value)
    {
        if (slider == null)
            return 1f;
        if (!float.IsFinite(value))
            return slider.Default;

        var snapped = slider.Min + MathF.Round((Math.Clamp(value, slider.Min, slider.Max) - slider.Min) / slider.Step) * slider.Step;
        return Math.Clamp(snapped, slider.Min, slider.Max);
    }
}
