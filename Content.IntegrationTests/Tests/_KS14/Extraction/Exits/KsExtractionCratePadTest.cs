#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The crate pad: an extraction point that sends no one out until a stamped manifest crate sits in its cradle, and
///         then sends the crate along in the contractor's pod, scored to them. Mechanism tests, on the fixture's test pad
///         and crates; the live pad and crate are checked as content.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedExtractionCratePadSystem))]
public sealed class KsExtractionCratePadTest : KsExtractionCratePadFixture
{
    [Test]
    public async Task EmptyAndUnstampedCradlesRefuse()
    {
        await SetUpPad();
        var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out var answer), Is.False, "an empty cradle should refuse");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.EmptyMessage.Id));
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(PadUid, KsExtractionPointVisuals.Live, out var live) && live, Is.True, "a point in an open raid should show itself live");
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "an empty pad should take no one"));

        var crateUid = await LoadCrate(UnstampedCratePrototype);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out var answer), Is.False, "a crate brought in, not stamped, should not do");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.UnstampedMessage.Id));
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(PadUid, KsExtractionCratePadVisuals.Loaded, out var loaded) && loaded, Is.True, "the pad should show its cradle loaded");
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "a pad with an unstamped crate should take no one");
            Assert.That(CradleItem(), Is.EqualTo(crateUid), "a refused crate should stay in the cradle");
        });
    }

    /// <summary>
    ///     A pad serving this raid turns away a crate stamped in another, and opens for one stamped in this one.
    /// </summary>
    [Test]
    public async Task CrateStampedInAnotherRaidRefuses()
    {
        await SetUpPad();
        var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid);
        var raidStamp = SEntMan.GetComponent<KsExtractionRuleComponent>(RuleUid).RaidStamp;
        await Server.WaitPost(() => Server.System<KsExtractionCratePadSystem>().SetRaidStamp((PadUid, padComponent), raidStamp));

        var staleUid = await LoadCrate(StaleCratePrototype);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsRaidLootSystem>().GetRaidStamp(staleUid), Is.Not.EqualTo(raidStamp), "precondition: stamped in another raid");
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out var answer), Is.False, "a crate of another raid should not do");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.StaleMessage.Id));
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "a pad with a stale crate should take no one");
            Assert.That(CradleItem(), Is.EqualTo(staleUid), "a refused crate should stay in the cradle");
            Assert.That(Server.System<ItemSlotsSystem>().TryEject(PadUid, padComponent.SlotId, user: null, out _), Is.True);
        });

        var thisRaidCrateUid = await LoadCrate(CratePrototype);
        // The test crate's stamp is its prototype's: the pad serves the raid that crate was stamped in.
        await Server.WaitPost(() => Server.System<KsExtractionCratePadSystem>().SetRaidStamp((PadUid, padComponent), Server.System<KsRaidLootSystem>().GetRaidStamp(thisRaidCrateUid)));
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out _), Is.True, "a crate of this raid should open the pad"));
    }

    /// <summary>
    ///     The crate goes aboard with the contractor, lands beside them at the return point, and scores once, before the
    ///         run is counted once. The cradle is empty after.
    /// </summary>
    [Test]
    public async Task StampedCrateRidesOutBesideItsContractorAndScoresOnce()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));

        var podUid = await BoardPod();
        await Server.WaitAssertion(() =>
        {
            Assert.That(CradleItem(), Is.Null, "the crate should leave the cradle");
            Assert.That(Server.System<SharedContainerSystem>().TryGetContainingContainer(crateUid, out var container) && container.Owner == podUid, Is.True, "the crate should ride in the contractor's pod");
            Assert.That(Score(), Is.Zero, "nothing should score before the top of the climb");
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(PadUid, KsExtractionCratePadVisuals.Loaded, out var loaded) && loaded, Is.False, "the pad should show its cradle empty");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "the contractor should be home");
            Assert.That(InContainer(crateUid), Is.False, "the crate should be out of the pod");
            Assert.That(Beside(crateUid, MobUid), Is.True, "the crate should land beside its contractor");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score to its contractor");
            Assert.That(Extractions(), Is.EqualTo(1), "the run should count once");

            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            Assert.That(scoring.ScoreCargo(ledger, (MobUid, SEntMan.GetComponent<KsRaidBodyComponent>(MobUid)), crateUid), Is.Zero, "a crate scored once scores nothing again");
        });
    }

    /// <summary>
    ///     A point with no pod sends the crate along at once.
    /// </summary>
    [Test]
    public async Task PadWithoutPodSendsTheCrateAlongAtOnce()
    {
        await SetUpPad(PadNoPodPrototype);
        var crateUid = await LoadCrate(CratePrototype);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "the contractor should be home");
            Assert.That(Beside(crateUid, MobUid), Is.True, "the crate should land beside its contractor");
            Assert.That(CradleItem(), Is.Null, "the cradle should be empty");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score to its contractor");
        });
    }

    [Test]
    public async Task CrateOfAPassengerThatDiesAboardIsSetDownOnThePad()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<MobStateSystem>().ChangeMobState(MobUid, MobState.Dead));
        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the crate should not leave with the pod");
            Assert.That(InContainer(crateUid), Is.False, "the crate should be set down");
            Assert.That(Beside(crateUid, PadUid), Is.True, "the crate should be set down on the pad");
            Assert.That(Beside(MobUid, PadUid), Is.True, "the body should be set down on the pad");
            Assert.That(Score(), Is.Zero, "nothing should score");
        });
    }

    [Test]
    public async Task PodDeletedMidClimbSetsTheCrateDown()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var podUid = await BoardPod();

        await Server.WaitPost(() => SEntMan.DeleteEntity(podUid));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the crate should not be deleted with its pod");
            Assert.That(Beside(crateUid, PadUid), Is.True, "the crate should be set down on the pad");
            Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "the passenger should stay in the raid");
            Assert.That(Score(), Is.Zero, "nothing should score");
        });
    }

    /// <summary>
    ///     The purge takes the passenger out at once, and the crate with them, scored once.
    /// </summary>
    [Test]
    public async Task PurgeMidClimbExtractsTheCrateWithItsContractor()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((RuleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(RuleUid))));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, RuleUid), Is.EqualTo(KsRaidPhase.Collapsing), "precondition: the purge started");
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "the passenger should be taken out as the purge starts");
            Assert.That(Beside(crateUid, MobUid), Is.True, "the crate should come out beside them");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score once");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the pod reaching the top should not take the crate");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the pod reaching the top should not score the crate again");
        });
    }

    /// <summary>
    ///     The live crate fits the live pad's cradle, and the live pad refuses an empty cradle with its own line.
    /// </summary>
    [Test]
    public async Task TheLiveCrateFitsTheLivePad()
    {
        if (!SProtoMan.HasIndex(LivePadPrototype))
            Assert.Ignore($"{LivePadPrototype} is module data and the module is not here.");

        if (!SProtoMan.HasIndex(LiveCratePrototype))
            Assert.Ignore($"{LiveCratePrototype} is module data and the module is not here.");

        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var padUid = SEntMan.SpawnAtPosition(LivePadPrototype, testMap.GridCoords);
            var mobUid = SEntMan.SpawnAtPosition(MobPrototype, testMap.GridCoords);
            var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(padUid);

            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(padUid, mobUid, out var answer), Is.False, "the live pad should refuse an empty cradle");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.EmptyMessage.Id));

            var crateUid = SEntMan.SpawnAtPosition(LiveCratePrototype, testMap.GridCoords);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(padUid, padComponent.SlotId, crateUid, user: null), Is.True, "the live pad's cradle should take the live crate");
        });
    }
}
