using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Events;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Vendors;
using Content.Shared._RMC14.Vendors;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Scores what a contractor carries back, keeps each player's scrip, and shows the tally at the round's end. Reacts
///         to the raid events and to ownership; reads nothing of the rule itself.
/// </summary>
public sealed partial class KsRaidScoringSystem : EntitySystem
{
    [Dependency] private KsRaidLootSystem _lootSystem = default!;
    [Dependency] private SharedCMAutomatedVendorSystem _automatedVendorSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;
    [Dependency] private EntityQuery<ActiveGameRuleComponent> _activeRuleQuery = default!;

    /// <summary>
    ///     The ledger to use: a running rule's, else any (an ended rule's keeps its ledger, so a rule started later must
    ///         win). One going out is skipped. Asks the rule's entity, not the rule system, which this does not know.
    /// </summary>
    public bool TryGetLedger(out Entity<KsRaidLedgerComponent> ledger)
    {
        ledger = default;
        var found = false;

        var query = EntityQueryEnumerator<KsRaidLedgerComponent>();
        while (query.MoveNext(out var ledgerUid, out var ledgerComponent))
        {
            if (ledgerComponent.LifeStage >= ComponentLifeStage.Stopping)
                continue;

            if (_activeRuleQuery.HasComp(ledgerUid))
            {
                ledger = (ledgerUid, ledgerComponent);
                return true;
            }

            if (found)
                continue;

            ledger = (ledgerUid, ledgerComponent);
            found = true;
        }

        return found;
    }

    [SubscribeLocalEvent]
    private void OnLedgerStartup(Entity<KsRaidLedgerComponent> ledger, ref ComponentStartup args)
    {
        var ev = new KsRaidLedgerChangedEvent();
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnLedgerShutdown(Entity<KsRaidLedgerComponent> ledger, ref ComponentShutdown args)
    {
        var ev = new KsRaidLedgerChangedEvent();
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Players who have come back from a raid, by score, highest first, then by name. A player who has only been
    ///         given a body has nothing to show yet.
    /// </summary>
    public List<(NetUserId UserId, KsRaidLedgerEntry Entry)> GetRanking(Entity<KsRaidLedgerComponent> ledger)
    {
        var ranking = new List<(NetUserId, KsRaidLedgerEntry)>(ledger.Comp.Entries.Count);
        foreach (var (userId, entry) in ledger.Comp.Entries)
        {
            if (entry.Extractions > 0)
                ranking.Add((userId, entry));
        }

        ranking.Sort((left, right) =>
        {
            var byScore = right.Item2.Score.CompareTo(left.Item2.Score);
            return byScore != 0 ? byScore : string.CompareOrdinal(left.Item2.Name, right.Item2.Name);
        });

        return ranking;
    }

    /// <summary>
    ///     A player's entry, if they have one.
    /// </summary>
    public bool TryGetEntry(Entity<KsRaidLedgerComponent> ledger, NetUserId userId, [NotNullWhen(true)] out KsRaidLedgerEntry? entry)
    {
        return ledger.Comp.Entries.TryGetValue(userId, out entry);
    }

    /// <summary>
    ///     A player's entry, made with the starting scrip when they have none yet.
    /// </summary>
    public KsRaidLedgerEntry EnsureEntry(Entity<KsRaidLedgerComponent> ledger, NetUserId userId)
    {
        if (!ledger.Comp.Entries.TryGetValue(userId, out var entry))
        {
            entry = new KsRaidLedgerEntry { Scrip = ledger.Comp.StartingScrip };
            ledger.Comp.Entries[userId] = entry;
        }

        return entry;
    }

    /// <summary>
    ///     Adds to a player's score, counts it as a run, and tells whoever follows the tally.
    /// </summary>
    public void AddScore(Entity<KsRaidLedgerComponent> ledger, Entity<KsRaidBodyComponent> body, int delta)
    {
        AddScore(ledger, body, delta, countRun: true);
    }

    /// <summary>
    ///     Scores cargo carried out beside a contractor (a crate pad's crate) to them: what it and its contents are worth
    ///         that was not scored before, marking it scored, without counting a run. The run is counted when the
    ///         contractor's extraction is (<see cref="KsRaidExtractedEvent"/>). Returns the score added.
    /// </summary>
    public int ScoreCargo(Entity<KsRaidLedgerComponent> ledger, Entity<KsRaidBodyComponent> body, EntityUid cargoUid)
    {
        var unscored = _lootSystem.TakeUnscored(cargoUid);
        var value = _lootSystem.GetUnitPrice(cargoUid) * unscored + SumUnscoredValue(cargoUid);
        var delta = (int) Math.Round(value * ledger.Comp.ScoreRate);

        AddScore(ledger, body, delta, countRun: false);
        return delta;
    }

    private void AddScore(Entity<KsRaidLedgerComponent> ledger, Entity<KsRaidBodyComponent> body, int delta, bool countRun)
    {
        var entry = EnsureEntry(ledger, body.Comp.UserId);
        entry.Score += delta;
        if (countRun)
            entry.Extractions++;

        entry.Name = MetaData(body.Owner).EntityName;

        var ev = new KsRaidScoreChangedEvent(ledger.Owner, body.Comp.UserId, entry.Score);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Adds to a player's scrip and carries the total over to the body they are in.
    /// </summary>
    public void AddScrip(Entity<KsRaidLedgerComponent> ledger, Entity<KsRaidBodyComponent> body, int delta)
    {
        var entry = EnsureEntry(ledger, body.Comp.UserId);
        entry.Scrip += delta;
        Mirror(ledger, body.Owner, entry);
    }

    /// <summary>
    ///     Takes scrip from a player's entry (made with the starting scrip if they have none), if it holds that much,
    ///         and carries the total over to their body. The entry is the authority, not the body's copy. False, and
    ///         nothing taken, when it holds less.
    /// </summary>
    public bool TrySpendScrip(Entity<KsRaidLedgerComponent> ledger, Entity<KsRaidBodyComponent> body, int amount)
    {
        if (EnsureEntry(ledger, body.Comp.UserId).Scrip < amount)
            return false;

        AddScrip(ledger, body, -amount);
        return true;
    }

    private void Mirror(Entity<KsRaidLedgerComponent> ledger, EntityUid bodyUid, KsRaidLedgerEntry entry)
    {
        var vendorUserComponent = EnsureComp<CMVendorUserComponent>(bodyUid);
        _automatedVendorSystem.SetExtraPoints((bodyUid, vendorUserComponent), ledger.Comp.PointsType, entry.Scrip);

        var ev = new KsRaidScripChangedEvent(bodyUid, entry.Scrip);
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        if (!_bodyQuery.TryComp(args.MobUid, out var bodyComponent))
            return;

        Entity<KsRaidLedgerComponent> ledger = (args.RuleUid, EnsureComp<KsRaidLedgerComponent>(args.RuleUid));
        var value = SumUnscoredValue(args.MobUid);

        // Also at zero, so the run counts and the name is current.
        AddScore(ledger, (args.MobUid, bodyComponent), (int) Math.Round(value * ledger.Comp.ScoreRate));
    }

    /// <summary>
    ///     What the contents of the entity are worth that was not scored before, marking it scored.
    /// </summary>
    private double SumUnscoredValue(EntityUid holderUid)
    {
        var value = 0d;
        if (!_containerManagerQuery.TryComp(holderUid, out var containerManagerComponent))
            return value;

        foreach (var container in _containerSystem.GetAllContainers(holderUid, containerManager: containerManagerComponent))
        {
            foreach (var containedUid in container.ContainedEntities)
            {
                var unscored = _lootSystem.TakeUnscored(containedUid);
                if (unscored > 0)
                    value += _lootSystem.GetUnitPrice(containedUid) * unscored;

                value += SumUnscoredValue(containedUid);
            }
        }

        return value;
    }

    [SubscribeLocalEvent]
    private void OnBodyAssigned(ref KsRaidBodyAssignedEvent args)
    {
        if (!TryGetLedger(out var ledger))
            return;

        var entry = EnsureEntry(ledger, args.UserId);
        entry.Name = MetaData(args.BodyUid).EntityName;
        Mirror(ledger, args.BodyUid, entry);
    }

    [SubscribeLocalEvent]
    private void OnVendorPointsSpent(ref KsVendorPointsSpentEvent args)
    {
        if (!TryGetLedger(out var ledger) || args.PointsType != ledger.Comp.PointsType)
            return;

        if (_bodyQuery.TryComp(args.Actor, out var bodyComponent))
            EnsureEntry(ledger, bodyComponent.UserId).Scrip = args.Remaining;
    }

    // A class event, raised on nothing in particular.
    [SubscribeLocalEvent]
    private void OnRoundEndText(RoundEndTextAppendEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidLedgerComponent>();
        while (query.MoveNext(out var ledgerUid, out var ledgerComponent))
        {
            var ranking = GetRanking((ledgerUid, ledgerComponent));
            if (ranking.Count == 0)
            {
                args.AddLine(Loc.GetString("ks-extraction-roundend-none"));
                continue;
            }

            args.AddLine(Loc.GetString("ks-extraction-roundend-header"));

            var rows = Math.Min(ranking.Count, ledgerComponent.RoundEndRows);
            for (var rank = 0; rank < rows; rank++)
            {
                var entry = ranking[rank].Entry;
                args.AddLine(Loc.GetString("ks-extraction-roundend-line",
                    ("rank", rank + 1),
                    ("name", entry.Name),
                    ("score", entry.Score),
                    ("scrip", entry.Scrip)));
            }
        }
    }
}
