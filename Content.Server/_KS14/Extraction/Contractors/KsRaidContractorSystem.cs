using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Contractors;

/// <summary>
///     Each raid map's contractor roster (<see cref="KsRaidContractorRosterComponent"/>), and the one rule for whether
///         a contractor on it counts as someone in the raid: the response's triggers and sites and the reinforcements'
///         sight and clearance all ask it. The roster stays as filled by <see cref="KsRaidDeployedEvent"/> and
///         emptied by extraction, so an admin ghost that used the pad, or a body its player left, stays on it and is
///         only not counted.
/// </summary>
public sealed partial class KsRaidContractorSystem : EntitySystem
{
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<KsRaidContractorGraceComponent> _graceQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsExtractionRuleComponent> _ruleQuery = default!;
    [Dependency] private EntityQuery<KsRaidContractorRosterComponent> _rosterQuery = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    ///     Whether <paramref name="contractorUid"/> is on <paramref name="raidMapUid"/>, a mob that is alive or
    ///         critical (a downed contractor is still someone to be seen; a ghost has no mob state and is neither),
    ///         and has a player attached, or had one within the rule's
    ///         <see cref="KsExtractionRuleComponent.ContractorLeaveGrace"/> (a body its player left for good is only a body).
    /// </summary>
    public bool IsPresent(EntityUid contractorUid, EntityUid raidMapUid)
    {
        return !TerminatingOrDeleted(contractorUid)
               && Transform(contractorUid).MapUid == raidMapUid
               && _mobStateQuery.TryComp(contractorUid, out var mobStateComponent)
               && mobStateComponent.CurrentState is MobState.Alive or MobState.Critical
               && (_actorQuery.HasComp(contractorUid)
                   || _graceQuery.TryComp(contractorUid, out var graceComponent) && _gameTiming.CurTime < graceComponent.GraceEnd);
    }

    /// <summary>
    ///     The mobs deployed onto <paramref name="raidMapUid"/> that have not extracted, present or not; empty for a map
    ///         nobody deployed onto.
    /// </summary>
    public IReadOnlyCollection<EntityUid> GetContractors(EntityUid raidMapUid)
    {
        return _rosterQuery.TryComp(raidMapUid, out var rosterComponent)
            ? rosterComponent.Contractors
            : Array.Empty<EntityUid>();
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> deployed onto <paramref name="raidMapUid"/> and has not extracted, present or not.
    /// </summary>
    public bool IsOnRoster(EntityUid raidMapUid, EntityUid uid)
    {
        return _rosterQuery.TryComp(raidMapUid, out var rosterComponent) && rosterComponent.Contractors.Contains(uid);
    }

    [SubscribeLocalEvent]
    private void OnDeployed(ref KsRaidDeployedEvent args)
    {
        var rosterComponent = EnsureComp<KsRaidContractorRosterComponent>(args.RaidMapUid);
        rosterComponent.RuleUid = args.RuleUid;
        rosterComponent.Contractors.Add(args.MobUid);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        // The rule has one raid map at a time, besides one being purged.
        var query = EntityQueryEnumerator<KsRaidContractorRosterComponent>();
        while (query.MoveNext(out var rosterComponent))
        {
            if (rosterComponent.RuleUid == args.RuleUid)
                rosterComponent.Contractors.Remove(args.MobUid);
        }
    }

    /// <summary>
    ///     The player let go of a body on a raid map: if it is a living mob, it keeps counting for the grace.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPlayerDetached(Entity<MobStateComponent> entity, ref PlayerDetachedEvent args)
    {
        if (entity.Comp.CurrentState is not (MobState.Alive or MobState.Critical)
            || Transform(entity.Owner).MapUid is not { } mapUid
            || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent)
            || !_ruleQuery.TryComp(raidMapComponent.RuleUid, out var ruleComponent)
            || ruleComponent.ContractorLeaveGrace <= TimeSpan.Zero)
            return;

        EnsureComp<KsRaidContractorGraceComponent>(entity.Owner).GraceEnd = _gameTiming.CurTime + ruleComponent.ContractorLeaveGrace;
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(Entity<KsRaidContractorGraceComponent> entity, ref PlayerAttachedEvent args)
    {
        RemCompDeferred<KsRaidContractorGraceComponent>(entity.Owner);
    }
}
