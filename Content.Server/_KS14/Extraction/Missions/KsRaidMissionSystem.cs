using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Missions;

/// <summary>
///     Owns the missions a round posts: generates them when a raid starts, keeps the boards' copies true, and claims a
///         mission for a contractor. What completes a mission is for the system of its kind to decide, and then to call
///         <see cref="TryClaim"/>; nothing here knows a kind.
/// </summary>
public sealed partial class KsRaidMissionSystem : SharedKsRaidMissionSystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsAnnouncementSystem _announcementSystem = default!;
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private EntityQuery<KsRaidMissionLedgerComponent> _ledgerQuery = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ActiveGameRuleComponent> _activeRuleQuery = default!;

    /// <summary>
    ///     The mission ledger to use: a running rule's, else any (as <see cref="KsRaidScoringSystem.TryGetLedger"/>). One
    ///         going out is skipped.
    /// </summary>
    public bool TryGetLedger([NotNullWhen(true)] out Entity<KsRaidMissionLedgerComponent> ledger)
    {
        ledger = default;
        var found = false;

        var query = EntityQueryEnumerator<KsRaidMissionLedgerComponent>();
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

    /// <summary>
    ///     Claims the posted mission at <paramref name="index"/> for <paramref name="userUid"/>: false, with nothing
    ///         changed, if there is none or the claim policy says it is taken. Marks it, pays what the reward pays on
    ///         a claim, and shows the change on every board.
    /// </summary>
    public bool TryClaim(Entity<KsRaidMissionLedgerComponent> ledger, int index, EntityUid userUid)
    {
        if (index < 0 || index >= ledger.Comp.Missions.Count)
            return false;

        var entry = ledger.Comp.Missions[index];
        var claimEvent = new KsRaidCanClaimMissionEvent(entry, userUid);
        RaiseLocalEvent(ref claimEvent);
        if (!claimEvent.Allowed)
            return false;

        entry.Claimed = true;
        entry.ClaimedByName = MetaData(userUid).EntityName;

        var scrip = entry.Reward.GetScripOnClaim(new KsRaidMissionContext(userUid));
        if (scrip != 0 && _scoringSystem.TryGetLedger(out var scoringLedger) && _bodyQuery.TryComp(userUid, out var bodyComponent))
            _scoringSystem.AddScrip(scoringLedger, (userUid, bodyComponent), scrip);

        MirrorToBoards(ledger.Comp.Missions);
        return true;
    }

    /// <summary>
    ///     A new raid replaces the list, once the loot is stamped so a generator can look at it.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(KsRaidLootSystem)])]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        if (!_ledgerQuery.TryComp(args.RuleUid, out var ledgerComponent))
            return;

        var generationArgs = new KsRaidMissionGenerationArgs(EntityManager, args.RaidMapUid, args.RaidIndex, args.RaidStamp, ledgerComponent.Missions, _random);
        var posted = new List<KsRaidMissionEntry>();
        foreach (var generator in ledgerComponent.Generators)
        {
            generator.Generate(generationArgs, posted);
        }

        ledgerComponent.Missions = posted;
        MirrorToBoards(posted);

        if (posted.Count > 0)
            AnnouncePosted(ledgerComponent);
    }

    private void AnnouncePosted(KsRaidMissionLedgerComponent ledgerComponent)
    {
        var query = EntityQueryEnumerator<KsRaidMissionBoardComponent>();
        while (query.MoveNext(out var boardUid, out var boardComponent))
        {
            PlayPosted((boardUid, boardComponent));
        }

        if (ledgerComponent.PostedMessage is { } message)
            _announcementSystem.AnnounceLine(Filter.Broadcast(), KsPopupMessage.Create(message), sound: null, color: ledgerComponent.PostedColor);
    }

    [SubscribeLocalEvent]
    private void OnBoardMapInit(Entity<KsRaidMissionBoardComponent> board, ref MapInitEvent args)
    {
        SetMissions(board, TryGetLedger(out var ledger) ? ledger.Comp.Missions : []);
    }

    /// <summary>
    ///     A ledger going takes the missions with it, and a rule starting or ending changes which ledger comes first:
    ///         the boards show the one now in use, or nothing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        MirrorToBoards(TryGetLedger(out var ledger) ? ledger.Comp.Missions : []);
    }

    [SubscribeLocalEvent]
    private void OnLedgerShutdown(Entity<KsRaidMissionLedgerComponent> ledger, ref ComponentShutdown args)
    {
        // The one going has its stage set, so the lookup skips it.
        MirrorToBoards(TryGetLedger(out var other) ? other.Comp.Missions : []);
    }

    private void MirrorToBoards(IReadOnlyList<KsRaidMissionEntry> missions)
    {
        // Every board, paused or not: a paused one must stay true to the ledger too.
        var query = AllEntityQuery<KsRaidMissionBoardComponent>();
        while (query.MoveNext(out var boardUid, out var boardComponent))
        {
            SetMissions((boardUid, boardComponent), missions);
        }
    }
}
