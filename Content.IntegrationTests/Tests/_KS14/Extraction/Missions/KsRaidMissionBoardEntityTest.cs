#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Tgui.Windows.Missions;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     The bounty board entity as a player meets it: its notes follow the open missions, its examine text and its
///         window say what is wanted in the viewer's language, the window follows a claim, and new work is announced to
///         everyone. The missions are the tests' own (a real item with names in both languages), the board is the live
///         prototype.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidMissionSystem))]
public sealed class KsRaidMissionBoardEntityTest : KsRaidMissionFixture
{
    private const string Russian = "ru-RU";

    private static readonly EntProtoId LiveBoard = "KsRaidMissionBoard";
    public static readonly EntProtoId WantedItem = "Crowbar";

    private readonly EntProtoId _liveRule = "KsExtractionRule";
    private readonly EntProtoId _announcingRule = "KsTestMissionAnnouncingRule";
    private readonly EntProtoId _unlistedBoard = "KsTestMissionUnlistedBoard";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    protected override EntProtoId RuleProto => _announcingRule;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestMissionRule
  id: KsTestMissionAnnouncingRule
  components:
  - type: KsRaidMissionLedger
    postedMessage: ks-extraction-missions-posted
    generators:
    - !type:KsTestWantedItemGenerator

- type: entity
  parent: KsRaidMissionBoard
  id: KsTestMissionUnlistedBoard
  components:
  - type: KsRaidMissionBoard
    showInExamine: false
";

    private EntityUid _liveBoard;

    private async Task SetUpLiveBoard()
    {
        await SetUpWorld();
        await Server.WaitPost(() =>
        {
            _liveBoard = SSpawnAtPosition(LiveBoard, MissionMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, Contractor);
        });
    }

    [Test]
    public async Task NotesFollowTheOpenMissions()
    {
        await SetUpLiveBoard();
        await Server.WaitPost(() => StartRaid(0));
        await Pair.RunTicksSync(5);

        Assert.That(await NoteState(), Is.EqualTo(NoteStateFor(PostedCount)), "one note for each posted mission");

        await Server.WaitPost(() => SEntMan.System<KsRaidMissionSystem>().TryClaim(Ledger(), 0, Contractor));
        await Pair.RunTicksSync(5);

        Assert.That(await NoteState(), Is.EqualTo(NoteStateFor(PostedCount - 1)), "a taken mission loses its note");
    }

    /// <summary>
    ///     A board that shows its missions elsewhere (a sell hatch, in its window) keeps them out of its examine text.
    /// </summary>
    [Test]
    public async Task ExamineFollowsTheExaminersLanguageAndCanBeOff()
    {
        await SetUpLiveBoard();
        string english = "", russian = "", unlisted = "", header = "", englishName = "", russianName = "";
        await Server.WaitAssertion(() =>
        {
            StartRaid(0);
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            var examineSystem = SEntMan.System<ExamineSystemShared>();
            var wanted = SProtoMan.Index(WantedItem);

            using (localization.BeginCultureScope("en-US"))
            {
                english = examineSystem.GetExamineText(_liveBoard, Contractor).ToMarkup();
                englishName = localization.GetLocalizedPrototypeName(wanted);
                header = Server.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-mission-examine-header");
            }

            using (localization.BeginCultureScope(Russian))
            {
                russian = examineSystem.GetExamineText(_liveBoard, Contractor).ToMarkup();
                russianName = localization.GetLocalizedPrototypeName(wanted);
            }

            var unlistedUid = SSpawnAtPosition(_unlistedBoard, MissionMap.GridCoords);
            Assert.That(BoardMissions(unlistedUid), Has.Count.EqualTo(PostedCount), "precondition: the board that lists nothing has the missions");
            using (localization.BeginCultureScope("en-US"))
                unlisted = examineSystem.GetExamineText(unlistedUid, Contractor).ToMarkup();
        });

        Assert.That(russianName, Is.Not.EqualTo(englishName), "precondition: the wanted item is named differently in the two languages");
        Assert.That(english, Does.Contain(englishName));
        Assert.That(russian, Does.Contain(russianName));
        Assert.That(russian, Does.Not.Contain(englishName), "the Russian examiner should not read the server's English");
        Assert.That(russian, Does.Match("[А-Яа-яЁё]"));

        Assert.That(english, Does.Contain(header), "control: a board that lists its missions has the header");
        Assert.That(unlisted, Does.Not.Contain(header), "a board set not to list its missions still has the header");
        Assert.That(unlisted, Does.Not.Contain(englishName), "a board set not to list its missions still names what is wanted");
    }

    [Test]
    public async Task WindowListsTheMissionsAndFollowsAClaim()
    {
        await SetUpLiveBoard();
        await Server.WaitPost(() => StartRaid(0));
        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => Server.System<SharedUserInterfaceSystem>().OpenUi(_liveBoard, KsRaidMissionBoardUiKey.Key, Contractor));
        await Pair.RunTicksSync(10);

        var rowsBefore = new List<Robust.Client.UserInterface.Control>();
        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            Assert.That(window.Rows, Has.Count.EqualTo(PostedCount));
            Assert.That(window.Rows.Any(row => row.Disabled), Is.False, "nothing is taken yet");
            Assert.That(window.EmptyNoticeShown, Is.False);
            rowsBefore.AddRange(window.Rows);
        });

        await Server.WaitPost(() => SEntMan.System<KsRaidMissionSystem>().TryClaim(Ledger(), 1, Contractor));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            var clientClaims = CEntMan.GetComponent<KsRaidMissionBoardComponent>(Pair.ToClientUid(_liveBoard)).Missions.Count(entry => entry.Claimed);
            Assert.That(window.Rows, Has.Count.EqualTo(PostedCount));
            Assert.That(window.Rows.Count(row => row.Disabled), Is.EqualTo(1), $"the claimed mission is crossed off in the open window (client holds {clientClaims} claims)");
            Assert.That(window.Rows, Is.EqualTo(rowsBefore), "a claim updates the rows in place and doesn't rebuild them");
        });
    }

    [Test]
    public async Task NewWorkIsAnnouncedToEveryone()
    {
        await SetUpLiveBoard();
        var probe = Client.System<KsAnnouncementProbeSystem>();
        await Client.WaitPost(() => probe.Records.Clear());

        await Server.WaitPost(() => StartRaid(0));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() => Assert.That(probe.Records, Has.Count.EqualTo(1), "posting new work is one chat line for the player"));
    }

    /// <summary>
    ///     The live rule posts a line when new work goes up (an owner ruling: everyone hears it, apart from the raid's
    ///         station announcements), in both languages. Needs the private module.
    /// </summary>
    [Test]
    public async Task LiveRuleSaysItInBothLanguages()
    {
        if (!SProtoMan.HasIndex(_liveRule))
            Assert.Ignore("The extraction rule is module data and the module is not here.");

        Assert.That(SProtoMan.Index(_liveRule).TryGetComponent<KsRaidMissionLedgerComponent>(out var ledger, SEntMan.ComponentFactory), Is.True,
            "the live rule has a mission ledger");
        Assert.That(ledger!.PostedMessage, Is.Not.Null, "the live rule's ledger should say something when it posts new work");

        string english = "", russian = "";
        await Server.WaitPost(() =>
        {
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            using (localization.BeginCultureScope("en-US"))
                english = Server.ResolveDependency<ILocalizationManager>().GetString(ledger.PostedMessage!.Value);
            using (localization.BeginCultureScope(Russian))
                russian = Server.ResolveDependency<ILocalizationManager>().GetString(ledger.PostedMessage!.Value);
        });
        Assert.That(english, Is.Not.EqualTo(ledger.PostedMessage!.Value.Id), "the line has an English text");
        Assert.That(russian, Does.Match("[А-Яа-яЁё]"), "the line has a Russian text");
    }

    private KsTguiMissionBoardWindow FindWindow()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsTguiMissionBoardWindow>().Single();
    }

    private async Task<string?> NoteState()
    {
        string? state = null;
        var boardUid = Pair.ToClientUid(_liveBoard);
        await Client.WaitPost(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(boardUid);
            Assert.That(spriteSystem.LayerMapTryGet((boardUid, spriteComponent), KsRaidMissionBoardLayers.Notes, out var layer, logMissing: false));
            state = spriteSystem.LayerGetRsiState((boardUid, spriteComponent), layer).Name;
        });
        return state;
    }

    private static string NoteStateFor(int openCount)
    {
        return $"notice-{openCount}";
    }
}

/// <summary>
///     Posts two missions for a real item, one paying a multiple and one flat scrip, so a board has both kinds of
///         reward to say.
/// </summary>
public sealed partial class KsTestWantedItemGenerator : KsRaidMissionGenerator
{
    public override void Generate(in KsRaidMissionGenerationArgs args, List<KsRaidMissionEntry> output)
    {
        output.Add(new KsRaidMissionEntry(new KsRaidSellItemObjective { Item = KsRaidMissionBoardEntityTest.WantedItem, RaidStamp = args.RaidStamp }, new KsRaidSalePriceMultipleReward()));
        output.Add(new KsRaidMissionEntry(new KsRaidSellItemObjective { Item = KsRaidMissionBoardEntityTest.WantedItem, RaidStamp = args.RaidStamp }, new KsRaidScripReward { Amount = 7 }));
    }
}
