#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Missions;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     The ledger posts missions when a raid starts, replaces them at the next one, and claims one for a contractor.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidMissionSystem))]
public sealed class KsRaidMissionRotationTest : KsRaidMissionFixture
{
    [Test]
    public async Task EachRaidReplacesThePostedMissions()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Ledger().Comp.Missions, Is.Empty, "nothing is posted before a raid starts");

            StartRaid(0);
            Assert.That(Labels(Ledger().Comp.Missions), Is.EqualTo(new[] { "0:0:0", "0:1:0" }));

            // The generators are told what was posted before.
            StartRaid(1);
            Assert.That(Labels(Ledger().Comp.Missions), Is.EqualTo(new[] { "1:0:2", "1:1:2" }));
        });
    }

    [Test]
    public async Task ClaimMarksOncePaysScripAndLastsOneRaid()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsRaidMissionSystem>();
            StartRaid(0);
            var before = GetScrip();

            Assert.That(system.TryClaim(Ledger(), 0, Contractor), Is.True);
            Assert.That(Ledger().Comp.Missions[0].Claimed);
            Assert.That(Ledger().Comp.Missions[0].ClaimedByName, Is.EqualTo(SEntMan.GetComponent<MetaDataComponent>(Contractor).EntityName));
            Assert.That(GetScrip(), Is.EqualTo(before + ClaimScrip));

            Assert.That(system.TryClaim(Ledger(), 0, Contractor), Is.False, "first claim wins; it is crossed off");
            Assert.That(system.TryClaim(Ledger(), PostedCount, Contractor), Is.False, "no such mission");
            Assert.That(system.TryClaim(Ledger(), -1, Contractor), Is.False, "no such mission");
            Assert.That(GetScrip(), Is.EqualTo(before + ClaimScrip), "a refused claim pays nothing");
            Assert.That(Ledger().Comp.Missions[1].Claimed, Is.False, "the other mission is untouched");

            StartRaid(1);
            Assert.That(Ledger().Comp.Missions, Has.Count.EqualTo(PostedCount), "the next raid posts its own missions");
            Assert.That(Ledger().Comp.Missions.Any(entry => entry.Claimed), Is.False, "a claim does not survive the next raid");
        });
    }
}
