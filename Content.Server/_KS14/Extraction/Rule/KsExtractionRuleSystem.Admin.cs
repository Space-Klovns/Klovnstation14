using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     What admins and tests may do to a running rule: each drives the transitions the rule makes by itself.
/// </summary>
public sealed partial class KsExtractionRuleSystem
{
    /// <summary>
    ///     Purges the raid that is open or being made now, as at the end of its time but at once, and starts making
    ///         another of the same place in the rule's list: the round goes on whichever raid this is, even the last,
    ///         and the raid does not count as completed. False when the round is already ending.
    /// </summary>
    /// <param name="theme">The theme to make it from; one of the raid's own at random when unset.</param>
    /// <param name="seed">The seed to make it from; a new random one when unset.</param>
    /// <param name="usedSeed">The seed the generation starts from: given again, it makes the same map.</param>
    public bool TryForceRegenerate(
        Entity<KsExtractionRuleComponent> rule,
        ProtoId<KsRaidThemePrototype>? theme,
        int? seed,
        out int usedSeed)
    {
        usedSeed = 0;

        if (rule.Comp.Phase == KsRaidPhase.Finished || rule.Comp.Raids.Count == 0)
            return false;

        switch (rule.Comp.Phase)
        {
            case KsRaidPhase.Generating:
                _generationSystem.Cancel(rule.Owner);
                break;
            case KsRaidPhase.Active when rule.Comp.RaidMapUid is { } activeMapUid:
                // The purge begins here, so whatever follows the timer reaching zero hears of it.
                var endingEv = new KsRaidEndingEvent(rule.Owner, activeMapUid, rule.Comp.RaidIndex);
                RaiseLocalEvent(ref endingEv);
                break;
        }

        TearDownRaid(rule);

        if (!rule.Comp.Repeat)
            rule.Comp.RaidIndex = Math.Min(rule.Comp.RaidIndex, rule.Comp.Raids.Count - 1);
        usedSeed = seed ?? RobustRandom.Next();
        BeginGeneration(rule, themeOverride: theme, seedOverride: usedSeed);
        return true;
    }

    /// <summary>
    ///     Active: moves the end of the raid to <paramref name="remaining"/> from now, to the purge. Warnings still
    ///         ahead of the new time are given again, those behind it are not. False in any other phase.
    /// </summary>
    public bool TrySetTimeRemaining(Entity<KsExtractionRuleComponent> rule, TimeSpan remaining)
    {
        if (rule.Comp.Phase != KsRaidPhase.Active || remaining < TimeSpan.Zero)
            return false;

        SeekNextWarning(rule, remaining);

        SetPhase(rule, KsRaidPhase.Active, Timing.CurTime + remaining);
        return true;
    }

    /// <summary>
    ///     Active: moves the end of the raid to now, so the purge begins on the next tick. For tests and admins.
    /// </summary>
    public void ForceEndRaid(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Active)
            SetPhase(rule, KsRaidPhase.Active, Timing.CurTime);
    }

    /// <summary>
    ///     Intermission: moves the next raid's start to now, so it is made on the next tick. For tests and admins.
    /// </summary>
    public void SkipIntermission(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Intermission)
            SetPhase(rule, KsRaidPhase.Intermission, Timing.CurTime);
    }
}
