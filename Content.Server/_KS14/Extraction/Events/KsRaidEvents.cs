using Robust.Shared.Network;

namespace Content.Server._KS14.Extraction.Events;

// The extraction mode's contract between its areas. All are broadcast, raised with RaiseLocalEvent(ref ev).

/// <summary>
///     A raid became active: populated, and the deploy pad is open. Raised after population and before the pad
///         accepts anyone.
/// </summary>
[ByRefEvent]
public readonly record struct KsRaidStartedEvent(EntityUid RuleUid, EntityUid RaidMapUid, int RaidIndex, TimeSpan EndTime);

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
///     Raised just before the raid map is queued for deletion.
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

[ByRefEvent]
public readonly record struct KsRaidScoreChangedEvent(EntityUid RuleUid, NetUserId UserId, int Score);
