using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Rule;

public sealed partial class KsExtractionRuleSystem
{
    /// <summary>
    ///     The raid map the entity is standing on.
    /// </summary>
    public bool TryGetRaidMap(EntityUid uid, [NotNullWhen(true)] out Entity<KsRaidMapComponent>? raidMap)
    {
        raidMap = null;

        if (Transform(uid).MapUid is not { } mapUid || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent))
            return false;

        raidMap = (mapUid, raidMapComponent);
        return true;
    }

    /// <summary>
    ///     Whether the map is the open raid of a rule.
    /// </summary>
    public bool IsActiveRaidMap(EntityUid mapUid)
    {
        return TryGetRule(mapUid, out var rule)
               && rule.Comp.Phase == KsRaidPhase.Active
               && rule.Comp.RaidMapUid == mapUid;
    }

    /// <summary>
    ///     The extraction rule running this round, whatever phase it is in.
    /// </summary>
    public bool TryGetActiveRule(out Entity<KsExtractionRuleComponent> rule)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out var ruleUid, out _, out var component, out _))
        {
            rule = (ruleUid, component);
            return true;
        }

        rule = default;
        return false;
    }

    /// <summary>
    ///     The raid that is open right now, with its rule.
    /// </summary>
    public bool TryGetActiveRaid(out Entity<KsExtractionRuleComponent> rule, out Entity<KsRaidMapComponent> raidMap)
    {
        var query = EntityQueryEnumerator<KsExtractionRuleComponent>();
        while (query.MoveNext(out var ruleUid, out var component))
        {
            if (component.Phase != KsRaidPhase.Active
                || component.RaidMapUid is not { } mapUid
                || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent))
                continue;

            rule = (ruleUid, component);
            raidMap = (mapUid, raidMapComponent);
            return true;
        }

        rule = default;
        raidMap = default;
        return false;
    }

    /// <summary>
    ///     The rule that made the raid map.
    /// </summary>
    public bool TryGetRule(EntityUid raidMapUid, out Entity<KsExtractionRuleComponent> rule)
    {
        rule = default;

        if (!_raidMapQuery.TryComp(raidMapUid, out var raidMap)
            || !RuleQuery.TryComp(raidMap.RuleUid, out var component))
            return false;

        rule = (raidMap.RuleUid, component);
        return true;
    }

    /// <summary>
    ///     Active: time left in the raid. Collapsing: zero. Otherwise null.
    /// </summary>
    public TimeSpan? GetTimeRemaining(Entity<KsExtractionRuleComponent?> rule)
    {
        if (!RuleQuery.Resolve(ref rule, logMissing: false) || rule.Comp is not { } component)
            return null;

        return component.Phase switch
        {
            KsRaidPhase.Active => component.PhaseEnd - Timing.CurTime,
            KsRaidPhase.Collapsing => TimeSpan.Zero,
            _ => null,
        };
    }

    /// <summary>
    ///     Intermission: time until the next raid is made. Null while one is being made, or when there is no next.
    /// </summary>
    public TimeSpan? GetTimeUntilNextRaid(Entity<KsExtractionRuleComponent?> rule)
    {
        if (!RuleQuery.Resolve(ref rule, logMissing: false)
            || rule.Comp is not { Phase: KsRaidPhase.Intermission } component)
            return null;

        return component.PhaseEnd - Timing.CurTime;
    }

    /// <summary>
    ///     Active: ends the raid now. For tests and admins.
    /// </summary>
    public void ForceEndRaid(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Active)
            SetPhase(rule, KsRaidPhase.Active, Timing.CurTime);
    }

    /// <summary>
    ///     Intermission: starts the next raid now. For tests and admins.
    /// </summary>
    public void SkipIntermission(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Intermission)
            SetPhase(rule, KsRaidPhase.Intermission, Timing.CurTime);
    }
}
