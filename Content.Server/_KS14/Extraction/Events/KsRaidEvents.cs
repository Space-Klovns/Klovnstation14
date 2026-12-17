using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Scoring;
using Robust.Shared.Network;

namespace Content.Server._KS14.Extraction.Events;

// The extraction mode's contract between its areas. All are broadcast, raised with RaiseLocalEvent(ref ev), unless
// their own docs say they are directed.

/// <summary>
///     The rule entered a phase, or the end of its current one moved (an admin ending a raid or an intermission early).
///         Raised before the phase's own event (<see cref="KsRaidStartedEvent"/>, <see cref="KsRaidEndingEvent"/>), so
///         anything that shows the phase has it by then.
/// </summary>
/// <param name="PhaseEnd">The rule's <see cref="KsExtractionRuleComponent.PhaseEnd"/>.</param>
/// <param name="RaidsLeft">
///     Whether the rule has another raid to make (<c>HasRaidsLeft</c>): in an intermission, whether one is to come.
/// </param>
[ByRefEvent]
public readonly record struct KsRaidPhaseChangedEvent(EntityUid RuleUid, KsRaidPhase Phase, TimeSpan PhaseEnd, bool RaidsLeft);

/// <summary>
///     A raid became active: populated, and the deploy pad is open. Raised after population and before the pad
///         accepts anyone. <paramref name="Warnings"/> are the raid's remaining-time marks, longest first.
/// </summary>
/// <param name="RaidIndex">The raid's place in its rule's run, for display; repeats across rules and re-rolls.</param>
/// <param name="RaidStamp">
///     The raid's identity, unique for the server's lifetime (<c>KsExtractionRuleComponent.RaidStamp</c>): what its loot
///         is stamped with, and what pads and bounties compare.
/// </param>
[ByRefEvent]
public readonly record struct KsRaidStartedEvent(
    EntityUid RuleUid,
    EntityUid RaidMapUid,
    int RaidIndex,
    int RaidStamp,
    TimeSpan EndTime,
    IReadOnlyList<TimeSpan>? Warnings = null);

/// <summary>
///     A warning time listed in the raid's data was crossed.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidWarningEvent(EntityUid RuleUid, EntityUid RaidMapUid, TimeSpan Remaining);

/// <summary>
///     The timer hit zero and the purge begins.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidEndingEvent(EntityUid RuleUid, EntityUid RaidMapUid, int RaidIndex);

/// <summary>
///     The raid map is about to be torn down, by the purge running out, an admin re-roll or its rule ending: raised
///         before anyone is taken off it, so what is still under way on it (a pod climbing away) can finish first.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidTearingDownEvent(EntityUid RuleUid, EntityUid RaidMapUid, int RaidIndex);

/// <summary>
///     Raised just before the raid map is queued for deletion, after everyone was taken off it.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidEndedEvent(EntityUid RuleUid, EntityUid RaidMapUid, int RaidIndex);

[ByRefEvent]
public readonly record struct KsRaidDeployedEvent(EntityUid RuleUid, EntityUid MobUid, EntityUid RaidMapUid);

/// <summary>
///     The mob is already back at the return point.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidExtractedEvent(EntityUid RuleUid, EntityUid MobUid);

/// <summary>
///     Raised at an extraction point once it has taken the mob back, before the run is counted
///         (<see cref="KsRaidExtractedEvent"/>): where a kind of point takes its price. Never raised for a refused use.
/// </summary>
/// <param name="RuleUid">The rule of the raid the mob left, whose ledger the run is counted in.</param>
[ByRefEvent]
public readonly record struct KsExtractionPointUsedEvent(EntityUid RuleUid, EntityUid MobUid);

/// <summary>
///     Raised on what an extraction point sent along with a mob (<see cref="KsExtractionPointLoadCargoEvent"/>), now at
///         the mob's feet at the return point, before the run is counted (<see cref="KsRaidExtractedEvent"/>). Raised
///         whether or not the point still stands: the cargo is delivered either way.
/// </summary>
/// <param name="RuleUid">The rule of the raid the mob left, whose ledger the cargo is scored in.</param>
/// <param name="PointUid">The point it left by; it may be gone.</param>
[ByRefEvent]
public readonly record struct KsExtractionCargoDeliveredEvent(EntityUid RuleUid, EntityUid MobUid, EntityUid PointUid);

/// <summary>
///     Raised at an extraction point that is sending a mob out, for what goes along: a kind of point that holds cargo
///         (a crate pad) hands it over in <see cref="CargoUid"/>, out of its own keeping. The cargo then travels with
///         the mob, or is set down on the point's tile if the mob doesn't make it.
/// </summary>
[ByRefEvent]
public record struct KsExtractionPointLoadCargoEvent(EntityUid MobUid)
{
    public EntityUid? CargoUid;
}

/// <summary>
///     Raised at an extraction point that accepted a mob, before it is taken back. A kind of point that carries the mob
///         off itself (an escape pod bay) sets <see cref="Handled"/>, and finishes the extraction later with
///         <c>KsExtractionPointSystem.TryCompleteExtraction</c>; unhandled, the mob is taken back at once.
/// </summary>
[ByRefEvent]
public record struct KsExtractionPointDepartEvent(EntityUid MobUid)
{
    public bool Handled;
}

[ByRefEvent]
public readonly record struct KsRaidScoreChangedEvent(EntityUid RuleUid, NetUserId UserId, int Score);

/// <summary>
///     The raid facility's power came up or went down: its bus (<c>KsPowerBusSystem</c>) went live or dead, by
///         sabotage, repair, <c>KsRaidPowerSystem.TrySwitchPower</c>, or the map unpausing when the raid opens. Every
///         fed light has been switched by the time this is raised.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidPowerChangedEvent(
    EntityUid RuleUid,
    EntityUid RaidMapUid,
    bool Powered,
    KsRaidPowerChangeCause Cause = KsRaidPowerChangeCause.Plant);

/// <summary>
///     One district's power of a raid with a power grid came up or went down: the bus channel of its strip's relay. Raised
///         for the core too (<see cref="KsRaidPowerChangedEvent"/> is the core's alone), and not for a district without a
///         strip of its own, which follows the core's. <paramref name="District"/> is a <c>KsRaidDistricts</c> id.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidDistrictPowerChangedEvent(
    EntityUid RuleUid,
    EntityUid RaidMapUid,
    int District,
    bool Powered,
    KsRaidPowerChangeCause Cause = KsRaidPowerChangeCause.Plant);

/// <summary>
///     What changed a raid facility's power (<see cref="KsRaidPowerChangedEvent"/>).
/// </summary>
public enum KsRaidPowerChangeCause : byte
{
    /// <summary>
    ///     Someone at the plant: sabotage, or putting it right.
    /// </summary>
    Plant,

    /// <summary>
    ///     The power first coming up, as the raid opens.
    /// </summary>
    Opening,

    /// <summary>
    ///     Switched from afar (<c>KsRaidPowerSystem.TrySwitchPower</c>): the site's response, or an admin.
    /// </summary>
    Remote,
}

/// <summary>
///     The raid's response force was set off: by the rule's response trigger <paramref name="TriggerIndex"/>, or by an
///         admin (-1). It arrives at <paramref name="ArriveAt"/>. Raised at most once a raid; nothing tells the
///         contractors but what listens to this (their chronometers) and what they see and hear on the map.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidResponseTriggeredEvent(EntityUid RuleUid, EntityUid RaidMapUid, int TriggerIndex, TimeSpan ArriveAt);

/// <summary>
///     The response force is on the raid map: <paramref name="Squads"/> squads, <paramref name="Members"/> mobs in all.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidResponseInsertedEvent(EntityUid RuleUid, EntityUid RaidMapUid, int Squads, int Members);

/// <summary>
///     A squad of the response force has reached the core (a member within the rule's arrive radius of the centre) and
///         settled there, with its arrival components. A squad that settled because its travel time ran out does not raise
///         this.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidResponseArrivedEvent(EntityUid RuleUid, EntityUid RaidMapUid, IReadOnlyList<EntityUid> Members);

/// <summary>
///     The override at the core began winding up, was cut short, ran (the purge brought forward to
///         <paramref name="EndTime"/>) or was stopped (the time put back, <paramref name="EndTime"/> the raid's end now).
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidOverrideChangedEvent(EntityUid RuleUid, EntityUid RaidMapUid, KsRaidOverrideStage Stage, TimeSpan EndTime);

/// <summary>
///     A mob went out into raw bluespace, or came back from it (<c>KsRaidDecoherenceSystem.IsExposed</c>). Broadcast,
///         for what the mob carries (its chronometer).
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidExposureChangedEvent(EntityUid MobUid, bool Exposed);

/// <summary>
///     Asked by the rule before each hit of the purge: how far it has reached. Unanswered, it reaches everything on the
///         raid map at once. Pure.
/// </summary>
/// <param name="Origin">Where it spreads from.</param>
/// <param name="Radius">How far from <see cref="Origin"/> it has reached; infinite once it reaches everything.</param>
[ByRefEvent]
public record struct KsRaidGetPurgeReachEvent(EntityUid RaidMapUid, bool Limited = false, System.Numerics.Vector2 Origin = default, float Radius = float.PositiveInfinity);

/// <summary>
///     Which ledger counts may have changed: one started or shut down, or a rule started or ended (an ended rule's ledger
///         stays, but a running rule's comes first). Whatever shows the ledger (hatches, boards) reads it again. Raised
///         by Scoring, which owns the ledgers. Broadcast.
/// </summary>
/// <param name="Terms">What the ledger now in use charges and pays; none while there is no ledger.</param>
[ByRefEvent]
public readonly record struct KsRaidLedgerChangedEvent(KsRaidLedgerTerms Terms);

/// <summary>
///     A rule started or ended: which ledger comes first may have changed, which Scoring works out and announces as
///         <see cref="KsRaidLedgerChangedEvent"/>. Broadcast.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidLedgerOrderChangedEvent;

/// <summary>
///     A contractor's scrip was set on their body (spent, earned, or copied over when they got the body): whatever
///         shows what a body can afford reads it again. Broadcast.
/// </summary>
/// <param name="BodyUid">The body whose balance is now <paramref name="Scrip"/>.</param>
[ByRefEvent]
public readonly record struct KsRaidScripChangedEvent(EntityUid BodyUid, int Scrip);

/// <summary>
///     A rule that was refused (another extraction rule is running) never ran: whatever keeps a ledger on the rule drops
///         it. Broadcast.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidRuleRefusedEvent(EntityUid RuleUid);

/// <summary>
///     Directed at the rule: the raid map it asked for is made, or could not be. Raised for a rule that still exists.
/// </summary>
/// <param name="MapUid">The new raid map, or null when generation failed or was cancelled.</param>
[ByRefEvent]
public readonly record struct KsRaidGenerationFinishedEvent(EntityUid? MapUid);
