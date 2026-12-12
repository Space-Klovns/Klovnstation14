#nullable enable
using Content.Server._KS14.Extraction.Missions;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     Boards show a copy of what the ledger posts, and the ledger's changes reach it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidMissionSystem))]
public sealed class KsRaidMissionMirrorTest : KsRaidMissionFixture
{
    [Test]
    public async Task BoardFollowsPostingAndClaims()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            Assert.That(BoardMissions(BoardUid), Is.Empty);

            StartRaid(0);
            Assert.That(Labels(BoardMissions(BoardUid)), Is.EqualTo(Labels(Ledger().Comp.Missions)));
            Assert.That(OpenCountShown(BoardUid), Is.EqualTo(PostedCount));
            Assert.That(BoardMissions(BoardUid)[0], Is.Not.SameAs(Ledger().Comp.Missions[0]), "the board holds a copy");

            SEntMan.System<KsRaidMissionSystem>().TryClaim(Ledger(), 1, Contractor);
            Assert.That(BoardMissions(BoardUid)[1].Claimed);
            Assert.That(BoardMissions(BoardUid)[1].ClaimedByName, Is.Not.Null);
            Assert.That(OpenCountShown(BoardUid), Is.EqualTo(PostedCount - 1));
        });
    }

    [Test]
    public async Task BoardBuiltLaterGetsWhatIsPosted()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            StartRaid(0);
            var lateBoard = SSpawnAtPosition(BoardProto, MissionMap.GridCoords);

            Assert.That(Labels(BoardMissions(lateBoard)), Is.EqualTo(Labels(Ledger().Comp.Missions)));
            Assert.That(OpenCountShown(lateBoard), Is.EqualTo(PostedCount));
        });
    }

    [Test]
    public async Task RuleEndingClearsTheBoards()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            StartRaid(0);
            Assert.That(BoardMissions(BoardUid), Is.Not.Empty, "precondition: something is posted");

            SEntMan.DeleteEntity(RuleUid);

            Assert.That(BoardMissions(BoardUid), Is.Empty);
            Assert.That(OpenCountShown(BoardUid), Is.EqualTo(0));
        });
    }
}
