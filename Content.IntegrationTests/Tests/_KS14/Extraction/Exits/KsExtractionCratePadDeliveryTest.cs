#nullable enable
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.Buckle;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     How a crate pad's crate is delivered: once only, whether or not its pad still stands, when the rule ends under its
///         pod, and never ejected for a contractor who can't leave. Mechanism tests, on the fixture's test pad and crates.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionCratePadSystem))]
public sealed class KsExtractionCratePadDeliveryTest : KsExtractionCratePadFixture
{
    [TestPrototypes]
    private const string Prototypes = @"
# Buckled for good: it can't be unbuckled within the hour.
- type: entity
  parent: KsTestRaidMob
  id: KsTestRaidMobStrappedDown
  components:
  - type: Buckle
    delay: 3600

- type: entity
  id: KsTestCratePadStrap
  components:
  - type: Strap
";

    private readonly EntProtoId _strappedMob = "KsTestRaidMobStrappedDown";
    private readonly EntProtoId _strap = "KsTestCratePadStrap";

    private bool Delivered(EntityUid crateUid)
    {
        return SEntMan.GetComponent<KsRaidManifestCrateComponent>(crateUid).Delivered;
    }

    /// <summary>
    ///     A crate brought out is delivered: back on the raid map (redeployed with it, or handed to a teammate), no pad
    ///         takes it again, with the pad's own line. It still sells: its loot is untouched.
    /// </summary>
    [Test]
    public async Task ADeliveredCrateOpensNoPadAgainAndStillSells()
    {
        await SetUpPad(PadNoPodPrototype);
        var crateUid = await LoadCrate(CratePrototype);
        var lootUnits = 0;
        await Server.WaitPost(() => lootUnits = Server.System<KsRaidLootSystem>().GetLoot(crateUid));

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "precondition: the contractor is home");
            Assert.That(Delivered(crateUid), Is.True, "the crate should be marked delivered");
            Assert.That(Server.System<KsRaidLootSystem>().GetLoot(crateUid), Is.EqualTo(lootUnits), "a delivered crate should still sell");
        });

        // Redeployed with the crate.
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(PadUid).Coordinates;
            Server.System<SharedTransformSystem>().SetCoordinates(MobUid, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(crateUid, coordinates);
            var slotId = SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid).SlotId;
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(PadUid, slotId, crateUid, user: null), Is.True);
        });
        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out var answer), Is.False, "a delivered crate should open no pad");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid).SpentMessage.Id));
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "the pad should take no one");
            Assert.That(CradleItem(), Is.EqualTo(crateUid), "the refused crate should stay in the cradle");
        });
    }

    /// <summary>
    ///     The pad deleted while its pod climbs: the crate still comes out beside its contractor, scored once and
    ///         delivered.
    /// </summary>
    [Test]
    public async Task TheCrateOfAPadDeletedMidClimbStillScores()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));
        var podUid = await BoardPod();

        await Server.WaitPost(() => SEntMan.DeleteEntity(PadUid));
        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "precondition: the contractor is home");
            Assert.That(Beside(crateUid, MobUid), Is.True, "the crate should land beside its contractor");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score to its contractor");
            Assert.That(Delivered(crateUid), Is.True, "the crate should be marked delivered");
        });
    }

    /// <summary>
    ///     The rule ending (no purge) while the pod climbs takes the passenger out at once, with the crate, scored once,
    ///         as the purge would: not killed and deleted with the raid map.
    /// </summary>
    [Test]
    public async Task TheRuleEndingMidClimbExtractsTheCrateWithItsContractor()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(CratePrototype);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));
        await BoardPod();

        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(RuleUid));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(MobUid), Is.True, "the passenger should not go with the raid map");
            Assert.That(MapOf(MobUid), Is.EqualTo(HomeMapUid), "the passenger should be taken out as the rule ends");
            Assert.That(Server.System<MobStateSystem>().IsAlive(MobUid), Is.True, "the passenger should come out alive");
            Assert.That(SEntMan.EntityExists(crateUid) && Beside(crateUid, MobUid), Is.True, "the crate should come out beside them");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score once");
        });
    }

    /// <summary>
    ///     A contractor who can't be let go of (buckled for good) is refused by any way out, and the crate stays in the
    ///         cradle rather than being ejected onto the floor. No error is logged.
    /// </summary>
    [TestCase(false, TestName = "AContractorWhoCannotLeaveAPadWithoutAPodKeepsTheCrateInTheCradle")]
    [TestCase(true, TestName = "AContractorWhoCannotLeaveAPadWithAPodKeepsTheCrateInTheCradle")]
    public async Task AContractorWhoCannotLeaveKeepsTheCrateInTheCradle(bool withPod)
    {
        await SetUpPad(withPod ? PadPrototype : PadNoPodPrototype, _strappedMob);
        var crateUid = await LoadCrate(CratePrototype);
        await Server.WaitPost(() =>
        {
            var strapUid = SEntMan.SpawnAtPosition(_strap, SEntMan.GetComponent<TransformComponent>(PadUid).Coordinates);
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(MobUid, user: null, strapUid, popup: false), Is.True, "precondition: buckled");
        });
        await Pair.RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(PadUid, MobUid, out _), Is.True, "precondition: the pad would take them");
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(MobUid, PadUid), Is.False, "a contractor who can't be let go of should be refused");
            Assert.That(MapOf(MobUid), Is.EqualTo(RaidMapUid), "the contractor should stay");
            Assert.That(CradleItem(), Is.EqualTo(crateUid), "the crate should stay in the cradle");
        });
    }

    /// <summary>
    ///     A pad placed on a raid that has opened (an admin's) serves that raid, as the pads there from the start do.
    /// </summary>
    [Test]
    public async Task APadPlacedOnAnOpenRaidServesIt()
    {
        await SetUpPad();
        await Server.WaitAssertion(() =>
        {
            var padUid = SEntMan.SpawnAtPosition(PadPrototype, SEntMan.GetComponent<TransformComponent>(PadUid).Coordinates);
            var raidStamp = SEntMan.GetComponent<KsExtractionRuleComponent>(RuleUid).RaidStamp;
            Assert.That(raidStamp, Is.Not.Zero, "precondition: the raid has a stamp");
            Assert.That(SEntMan.GetComponent<KsExtractionCratePadComponent>(padUid).RaidStamp, Is.EqualTo(raidStamp));
        });
    }
}
