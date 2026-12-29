#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Integrity;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Integrity;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._KS14.Integrity;

/// <summary>
///     What becomes of a finding: admins get a coloured chat alert with a sound and see the verdict in their player
///         list, once per finding; and admins are themselves left alone.
/// </summary>
/// <remarks>
///     The one client is both the admin who is told and the player who is told about, so the exemption is off except
///         where it is the subject.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsIntegrityAdminPolicy))]
public sealed class KsIntegrityAdminPolicyTest : GameTest
{
    /// <summary>
    ///     Alerts wait on the real clock for the admin rank to load, so a wait is by that clock too.
    /// </summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private const string FlaggedColor = "#12AB34";
    private const string FlaggedSound = "/Audio/Effects/adminhelp.ogg";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private KsIntegrityServerManager Manager => Pair.Server.ResolveDependency<KsIntegrityServerManager>();
    private IKsIntegrityPolicy Policy => Pair.Server.ResolveDependency<IKsIntegrityPolicy>();
    private ICommonSession Session => Pair.Player!;

    [TearDown]
    public async Task ForgetFindings()
    {
        await Pair.Server.WaitPost(() => Manager.ForgetSession(Session));
    }

    private async Task SetUpAdmin(bool exempt)
    {
        await OverrideCVar(Side.Server, KsCCVars.IntegrityExemptAdmins, exempt);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityAlertFlaggedColor, FlaggedColor);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityAlertFlaggedSound, FlaggedSound);
        // Long enough that the real client is never challenged during a test.
        await OverrideCVar(Side.Server, KsCCVars.IntegrityChallengeInterval, 86400f);
        await Pair.Server.WaitPost(() =>
        {
            Pair.Server.ResolveDependency<IAdminManager>().PromoteHost(Session);
            Manager.ForgetSession(Session);
        });
        await OverrideCVar(Side.Server, KsCCVars.IntegrityEnabled, true);
        await Pair.RunTicksSync(5);
    }

    private static KsIntegrityReportMessage Report(uint sequence, KsIntegrityFindingCode code, KsIntegritySeverity severity)
    {
        var report = new KsIntegrityReportMessage { Sequence = sequence };
        report.Findings.Add(new KsIntegrityFinding(KsIntegrityProbeId.BaitFrame, code, severity, 1, "test"));
        report.Digest = report.ComputeDigest();
        return report;
    }

    private async Task WaitUntil(Func<Task<bool>> condition, string message)
    {
        var deadline = DateTime.UtcNow + MaxWait;
        while (!await condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(deadline), message);
            await Pair.RunTicksSync(5);
            await Task.Delay(50);
        }
    }

    private async Task<ChatMessage[]> Alerts(string containing = nameof(KsIntegrityProbeId.BaitFrame))
    {
        ChatMessage[] alerts = [];
        await Pair.Client.WaitPost(() => alerts = Pair.Client.ResolveDependency<IUserInterfaceManager>()
            .GetUIController<ChatUIController>()
            .History
            .Select(entry => entry.Item2)
            .Where(message => message.Channel == ChatChannel.AdminAlert && message.Message.Contains(containing))
            .ToArray());
        return alerts;
    }

    private async Task<PlayerInfo?> ListedPlayer()
    {
        PlayerInfo? info = null;
        await Pair.Client.WaitPost(() => info = Pair.Client.System<Content.Client.Administration.Systems.AdminSystem>()
            .PlayerList
            .SingleOrDefault(player => player.SessionId == Session.UserId));
        return info;
    }

    [Test]
    public async Task AFindingAlertsAdminsOnceAndShowsInThePlayerList()
    {
        await SetUpAdmin(exempt: false);
        var before = (await Alerts()).Length;

        await Pair.Server.WaitAssertion(() => Assert.That(
            Manager.HandleReport(Session, Report(1_000_000, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive)),
            Is.EqualTo(KsIntegrityReportVerdict.AcceptedUnsolicited)));

        await WaitUntil(async () => (await Alerts()).Length > before, "No alert reached the admin.");
        await WaitUntil(async () => (await ListedPlayer())?.KsIntegrityStatus == KsIntegrityStatus.Flagged,
            "The admin's player list never showed the player as flagged.");

        var alert = (await Alerts()).Last();
        var listed = await ListedPlayer();
        Assert.Multiple(() =>
        {
            Assert.That(alert.MessageColorOverride, Is.EqualTo(Color.FromHex(FlaggedColor)), "the alert has the configured colour");
            Assert.That(alert.AudioPath, Is.EqualTo(FlaggedSound), "the alert plays the configured sound");
            Assert.That(alert.Message, Does.Contain(Session.Name));
            Assert.That(listed!.KsIntegrityEvidence, Does.Contain(nameof(KsIntegrityFindingCode.OwnFrameMissing)));
        });

        // The same finding again is no news; a milder one is, and doesn't soften the verdict.
        await Pair.Server.WaitPost(() =>
        {
            Manager.HandleReport(Session, Report(1_000_001, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive));
            Manager.HandleReport(Session, Report(1_000_002, KsIntegrityFindingCode.UnknownFrame, KsIntegritySeverity.Suspicious));
        });
        await WaitUntil(async () => (await Alerts()).Length > before + 1, "A new finding on a flagged player raised no alert.");

        var second = (await Alerts()).Last();
        Assert.That(second.Message, Does.Not.Contain(nameof(KsIntegrityFindingCode.OwnFrameMissing)), "an old finding was announced again");
        await WaitUntil(async () => (await ListedPlayer())!.KsIntegrityEvidence.Contains(nameof(KsIntegrityFindingCode.UnknownFrame)),
            "Evidence added to a flagged player never reached the player list.");
        Assert.That((await ListedPlayer())!.KsIntegrityStatus, Is.EqualTo(KsIntegrityStatus.Flagged));
    }

    /// <summary>
    ///     Found and gone within the second alerts are held for
    /// </summary>
    [Test]
    public async Task AFindingOnAPlayerWhoLeavesAtOnceStillAlerts()
    {
        await SetUpAdmin(exempt: true);
        await OverrideCVar(Side.Server, CCVars.ConsoleLoginLocal, false); // or the other player is a host too
        var before = (await Alerts()).Length;
        var leaver = await Pair.Server.AddDummySession();
        await WaitUntil(async () =>
        {
            var ready = false;
            await Pair.Server.WaitPost(() => ready = Policy.IsReady(leaver));
            return ready;
        }, "precondition: the player's rank is known");

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(Manager.HandleReport(leaver, Report(1, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive)),
                Is.EqualTo(KsIntegrityReportVerdict.AcceptedUnsolicited));
            Pair.Server.PlayerMan.SetStatus(leaver, SessionStatus.Disconnected);
        });

        await WaitUntil(async () => (await Alerts()).Length > before, "the finding left with the player");
        Assert.That((await Alerts()).Last().Message, Does.Contain(leaver.Name));
        await Pair.RunTicksSync(5);
        await Task.Delay(1500);
        await Pair.RunTicksSync(5);
        Assert.That(await Alerts(), Has.Length.EqualTo(before + 1), "told of twice");
    }

    [Test]
    public async Task AdminsAreLeftAloneEvenDeadminned()
    {
        await SetUpAdmin(exempt: true);

        foreach (var deadminned in new[] { false, true })
        {
            await Pair.Server.WaitAssertion(() =>
            {
                if (deadminned)
                    Pair.Server.ResolveDependency<IAdminManager>().DeAdmin(Session);

                Assert.That(Manager.ChallengeNow(Session), Is.False, $"an admin was challenged (de-adminned: {deadminned})");
                Assert.That(Manager.HandleReport(Session, Report(2_000_000, KsIntegrityFindingCode.OwnFrameMissing, KsIntegritySeverity.Definitive)),
                    Is.EqualTo(KsIntegrityReportVerdict.Exempt));
                Assert.That(Policy.GetStatus(Session.UserId), Is.EqualTo(KsIntegrityStatus.Exempt));
                Assert.That(Policy.GetEvidence(Session.UserId), Is.Empty);
            });
        }

        await Pair.Server.WaitPost(() => Pair.Server.ResolveDependency<IAdminManager>().ReAdmin(Session));
    }

    [Test]
    public async Task OutcomesMakeTheStatusAnAdminWouldExpect()
    {
        await SetUpAdmin(exempt: false);

        await Pair.Server.WaitAssertion(() =>
        {
            KsIntegrityStatus Status() => Policy.GetStatus(Session.UserId);

            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.Pending));
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Answered);
            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.Clean));

            for (var i = 1; i < KsIntegrityAdminPolicy.UnansweredLimit; i++)
                Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.NoAnswer);
            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.Clean), "a single lost answer was held against the player");

            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.NoAnswer);
            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.NoResponse));
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Answered);
            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.Clean), "a client that answers again has recovered");

            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.NoEcho);
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Answered);
            Assert.That(Status(), Is.EqualTo(KsIntegrityStatus.Suspicious), "a later good answer cleared a finding");
        });
    }

    /// <summary>
    ///     A slow client sends incomplete reports too: the list shows them, admins hear only of a run of them, and none
    ///         of it is ever held against the player.
    /// </summary>
    [Test]
    public async Task IncompleteReportsAreShownAndOnlyARunOfThemAlerts()
    {
        const int Limit = 4;
        await SetUpAdmin(exempt: false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityIncompleteLimit, Limit);
        await WaitUntil(async () =>
        {
            var ready = false;
            await Pair.Server.WaitPost(() => ready = Policy.IsReady(Session));
            return ready;
        }, "precondition: an alert would not be held back");

        // The alert is whatever the message says around the player's name.
        var alertText = Pair.Server.ResolveDependency<ILocalizationManager>()
            .GetString("ks-integrity-alert-incomplete", ("player", Session.Name));
        var before = (await Alerts(alertText)).Length;

        async Task Close(KsIntegrityChallengeOutcome outcome, int times = 1)
        {
            for (var i = 0; i < times; i++)
                await Pair.Server.WaitPost(() => Policy.ChallengeClosed(Session, outcome));
        }

        async Task AssertNoAlert(string message)
        {
            // Alerts go out once a second.
            await Task.Delay(1500);
            await Pair.RunTicksSync(10);
            Assert.That(await Alerts(alertText), Has.Length.EqualTo(before), message);
        }

        await Close(KsIntegrityChallengeOutcome.Answered);
        await Close(KsIntegrityChallengeOutcome.Incomplete);
        await WaitUntil(async () => (await ListedPlayer())?.KsIntegrityStatus == KsIntegrityStatus.Incomplete,
            "The admin's player list never showed the report as incomplete.");
        await AssertNoAlert("one short report alone raised an alarm");

        await Close(KsIntegrityChallengeOutcome.Incomplete, Limit - 2);
        await Close(KsIntegrityChallengeOutcome.Answered);
        await WaitUntil(async () => (await ListedPlayer())?.KsIntegrityStatus == KsIntegrityStatus.Clean, "A full report did not clear it.");
        await Close(KsIntegrityChallengeOutcome.Incomplete, Limit - 1);
        await AssertNoAlert("a full report did not start the count over");

        // Silence is no full report.
        await Close(KsIntegrityChallengeOutcome.NoAnswer);
        await Pair.Server.WaitAssertion(() => Assert.That(Policy.GetStatus(Session.UserId), Is.EqualTo(KsIntegrityStatus.Incomplete)));

        await Close(KsIntegrityChallengeOutcome.Incomplete);
        await WaitUntil(async () => (await Alerts(alertText)).Length > before, "A run of incomplete reports raised no alert.");
        await Close(KsIntegrityChallengeOutcome.Incomplete, Limit);
        await Task.Delay(1500);
        await Pair.RunTicksSync(10);
        Assert.That(await Alerts(alertText), Has.Length.EqualTo(before + 1), "the same run was announced again");

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(Policy.GetStatus(Session.UserId), Is.EqualTo(KsIntegrityStatus.Incomplete), "it became more than incomplete");
            Assert.That(Policy.GetEvidence(Session.UserId), Is.Empty, "it was kept as evidence");
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Answered);
            Assert.That(Policy.GetStatus(Session.UserId), Is.EqualTo(KsIntegrityStatus.Clean), "it outlived a full report");
        });
    }

    /// <summary>
    ///     The alert for incomplete reports says that they are no evidence, so it doesn't follow one that lists some, nor
    ///         are they listed in it.
    /// </summary>
    [Test]
    public async Task IncompleteReportsStayOutOfAlertsAboutEvidence()
    {
        await SetUpAdmin(exempt: false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityIncompleteLimit, 2);
        await WaitUntil(async () =>
        {
            var ready = false;
            await Pair.Server.WaitPost(() => ready = Policy.IsReady(Session));
            return ready;
        }, "precondition: an alert would not be held back");

        var before = (await Alerts(string.Empty)).Length;
        await Pair.Server.WaitPost(() =>
        {
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Incomplete);
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Incomplete);
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.NoEcho);
        });
        await WaitUntil(async () => (await Alerts(string.Empty)).Length > before, "The evidence raised no alert.");
        var alert = (await Alerts(string.Empty)).Last().Message;
        Assert.That(alert, Does.Contain(nameof(KsIntegrityChallengeOutcome.NoEcho)));
        Assert.That(alert, Does.Not.Contain(nameof(KsIntegrityChallengeOutcome.Incomplete)));

        await Pair.Server.WaitPost(() =>
        {
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Answered);
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Incomplete);
            Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Incomplete);
        });
        await Task.Delay(1500);
        await Pair.RunTicksSync(10);
        Assert.That(await Alerts(string.Empty), Has.Length.EqualTo(before + 1), "a client with evidence against it was also announced as merely incomplete");
    }

    /// <summary>
    ///     However low the limit is set.
    /// </summary>
    [Test]
    public async Task OneIncompleteReportNeverAlerts()
    {
        await SetUpAdmin(exempt: false);
        await OverrideCVar(Side.Server, KsCCVars.IntegrityIncompleteLimit, 1);
        await WaitUntil(async () =>
        {
            var ready = false;
            await Pair.Server.WaitPost(() => ready = Policy.IsReady(Session));
            return ready;
        }, "precondition: an alert would not be held back");

        var before = (await Alerts(string.Empty)).Length;
        await Pair.Server.WaitPost(() => Policy.ChallengeClosed(Session, KsIntegrityChallengeOutcome.Incomplete));
        await Task.Delay(1500);
        await Pair.RunTicksSync(10);
        Assert.That(await Alerts(string.Empty), Has.Length.EqualTo(before));
    }
}
