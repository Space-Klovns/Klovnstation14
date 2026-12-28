#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Content.Shared.Database;
using Robust.Shared.Network;
using ClientMenuSystem = Content.Client._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using ServerMenuSystem = Content.Server._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     The F7 menu's requests are answered for an active admin and nobody else, and no faster than the menu ever asks.
/// </summary>
[TestOf(typeof(ServerMenuSystem))]
public sealed class KsAdminMenuPermissionTest : KsAdminMenuTestBase
{
    private int _answers;

    private async Task<int> Ask(int requests)
    {
        var before = _answers;
        await Client.WaitPost(() =>
        {
            var system = Client.System<ClientMenuSystem>();
            for (var i = 0; i < requests; i++)
                system.RequestPlayers();
        });

        // Generously past the server's gap, so a refusal can only be the permission or the gap itself.
        await Pair.RunTicksSync(10);
        return _answers - before;
    }

    private async Task WaitOutTheGap()
    {
        var ticks = (int) Math.Ceiling(ServerMenuSystem.PlayersMinGap.TotalSeconds * Server.ResolveDependency<IGameTiming>().TickRate) + 5;
        await Pair.RunTicksSync(ticks);
    }

    [SetUp]
    public async Task CountAnswers()
    {
        _answers = 0;
        var system = Client.System<ClientMenuSystem>();
        Action counter = () => _answers++;
        await Client.WaitPost(() => system.PlayersUpdated += counter);
        AddCleanUp(() => Client.WaitPost(() => system.PlayersUpdated -= counter));
    }

    [Test]
    public async Task AnAdminIsAnsweredWithTheRoundInfo()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);

        Assert.That(await Ask(1), Is.EqualTo(1), "an admin is answered");

        await Client.WaitPost(() => Client.System<ClientMenuSystem>().RequestRound());
        await Pair.RunTicksSync(10);
        var round = Client.System<ClientMenuSystem>().LastRound!;
        var ticker = Server.System<GameTicker>();
        Assert.That(round.RoundId, Is.EqualTo(ticker.RoundId));
        Assert.That(round.PresetId, Is.EqualTo((ticker.CurrentPreset ?? ticker.Preset)?.ID));
    }

    [Test]
    public async Task ADeAdminnedAdminIsNotAnswered()
    {
        var admins = Server.ResolveDependency<IAdminManager>();
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);
        Assert.That(await Ask(1), Is.EqualTo(1), "answered while an admin");

        await Server.WaitPost(() => admins.DeAdmin(ServerSession!));
        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(0), "no answer once de-adminned");

        await Server.WaitPost(() => admins.ReAdmin(ServerSession!));
        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(1), "answered again when re-adminned");
    }

    [Test]
    public async Task RequestsCloserThanTheGapAreAnsweredOnce()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);

        var before = _answers;
        Assert.That(await Ask(5), Is.EqualTo(1), "five requests in one tick start one answer at once");

        await WaitOutTheGap();
        Assert.That(_answers - before, Is.EqualTo(2), "the other four collapse into one answer, after the gap, to the latest");
        Assert.That(Client.System<ClientMenuSystem>().LastPlayers, Is.Not.Null);

        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(1), "after the gap the server answers again");
    }

    private async Task<KsAdminMenuPlayerExtras> OwnExtras()
    {
        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(1), "the admin is answered");
        var players = Client.System<ClientMenuSystem>().LastPlayers!.Players;
        return players.Single(extras => extras.UserId == ServerSession!.UserId);
    }

    [Test]
    public async Task AHostIsSentTheAddressAndEveryFlaggedField()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);

        var extras = await OwnExtras();
        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.Not.Null, "a host holds Pii");
            Assert.That(extras.ServerBanCount, Is.Not.Null, "and Ban");
            Assert.That(extras.NotesCount, Is.Not.Null, "and may view notes");
            Assert.That(extras.ConnectedFor, Is.Not.Null, "the connected player has been connected for some time");
        });
    }

    [Test]
    public async Task AnAdminWithoutPiiIsNeverSentTheAddress()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Logs);

        var extras = await OwnExtras();
        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.Null);
            Assert.That(extras.Hwid, Is.Null);
            Assert.That(extras.SharedWith, Is.Null);
            Assert.That(extras.ServerBanCount, Is.Not.Null, "Ban is held");
            Assert.That(extras.NotesCount, Is.Null, "ViewNotes is not");
        });
    }

    [Test]
    public async Task AnAdminWithoutBanIsNeverSentBanFields()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Pii);

        var extras = await OwnExtras();
        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.Not.Null, "Pii is held");
            Assert.That(extras.ServerBanCount, Is.Null);
            Assert.That(extras.RoleBanCount, Is.Null);
            Assert.That(extras.LastBanReason, Is.Null);
            Assert.That(extras.HasActiveBan, Is.Null);
        });
    }

    private int _bansAnswers;

    private async Task<int> AskBans()
    {
        var before = _bansAnswers;
        await Client.WaitPost(() => Client.System<ClientMenuSystem>().RequestBans(new KsAdminBanQueryParams(null, null, KsAdminBanStatusFilter.All, 0)));
        await Pair.RunTicksSync(30);
        return _bansAnswers - before;
    }

    private async Task WaitOutTheBansGap()
    {
        var ticks = (int) Math.Ceiling(ServerMenuSystem.BansMinGap.TotalSeconds * Server.ResolveDependency<IGameTiming>().TickRate) + 5;
        await Pair.RunTicksSync(ticks);
    }

    [Test]
    public async Task OnlyAnAdminWithTheBanFlagIsAnsweredTheBansList()
    {
        var system = Client.System<ClientMenuSystem>();
        Action counter = () => _bansAnswers++;
        await Client.WaitPost(() => system.BansUpdated += counter);
        AddCleanUp(() => Client.WaitPost(() => system.BansUpdated -= counter));

        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Logs);
        Assert.That(await AskBans(), Is.EqualTo(0), "an admin without Ban is not told the bans");

        // The same account, given the flag.
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban);

        await WaitOutTheBansGap();
        Assert.That(await AskBans(), Is.EqualTo(1), "with Ban the same request is answered");

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.DeAdmin(ServerSession!));
        await WaitOutTheBansGap();
        Assert.That(await AskBans(), Is.EqualTo(0), "a de-adminned admin is not answered");
    }

    /// <summary>
    ///     Sends a request and pauses it after the database call answered, then runs whilePaused with the request still
    ///         waiting, and lets it continue. The seam is always cleared before returning.
    /// </summary>
    private async Task RunPausedAfterDatabase(Func<Task> sendRequest, Func<Task> whilePaused, string what)
    {
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var menu = Server.System<ServerMenuSystem>();
        try
        {
            await Server.WaitPost(() => menu.KsAfterDatabaseForTest = () =>
            {
                entered.TrySetResult();
                return release.Task;
            });

            await sendRequest();

            for (var i = 0; i < 100 && !entered.Task.IsCompleted; i++)
                await Pair.RunTicksSync(1);
            Assert.That(entered.Task.IsCompleted, Is.True, $"{what} did not reach the database");

            await whilePaused();
            release.TrySetResult();
            await Pair.RunTicksSync(30);
        }
        finally
        {
            release.TrySetResult();
            await Server.WaitPost(() => menu.KsAfterDatabaseForTest = null);
            await Pair.RunTicksSync(5);
        }
    }

    [Test]
    public async Task AnAdminDeAdminnedWhileTheBansDatabaseAnswersIsNotSentThePage()
    {
        var system = Client.System<ClientMenuSystem>();
        var answers = 0;
        Action counter = () => answers++;
        await Client.WaitPost(() => system.BansUpdated += counter);
        AddCleanUp(() => Client.WaitPost(() => system.BansUpdated -= counter));

        await BecomeFullAdmin();
        await WaitOutTheBansGap();
        var admins = Server.ResolveDependency<IAdminManager>();

        await RunPausedAfterDatabase(
            () => Client.WaitPost(() => system.RequestBans(AllBans)),
            () => Server.WaitPost(() => admins.DeAdmin(ServerSession!)),
            "the bans request");

        Assert.That(answers, Is.EqualTo(0), "a de-adminned admin is not sent the bans page that finished afterwards");
    }

    [Test]
    public async Task AnAdminLosingPiiWhileTheAddressLookupAnswersIsNotSentThePage()
    {
        var system = Client.System<ClientMenuSystem>();
        var answers = 0;
        Action counter = () => answers++;
        await Client.WaitPost(() => system.BansUpdated += counter);
        AddCleanUp(() => Client.WaitPost(() => system.BansUpdated -= counter));

        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii);
        await WaitOutTheBansGap();

        await RunPausedAfterDatabase(
            () => Client.WaitPost(() => system.RequestBans(new KsAdminBanQueryParams("203.0.113.7", null, KsAdminBanStatusFilter.All, 0))),
            () => BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban),
            "the address bans lookup");

        Assert.That(answers, Is.EqualTo(0), "Pii was revoked while the database worked");
    }

    [Test]
    public async Task APlayerDetailsRequestPausedAtTheDatabaseIsNotAnsweredAfterDeAdmin()
    {
        var userId = ServerSession!.UserId;
        var system = Client.System<ClientMenuSystem>();
        var answers = 0;
        Action<KsAdminMenuPlayerDetailsEvent> counter = _ => answers++;
        await Client.WaitPost(() => system.PlayerDetailsReceived += counter);
        AddCleanUp(() => Client.WaitPost(() => system.PlayerDetailsReceived -= counter));

        await BecomeFullAdmin();
        var admins = Server.ResolveDependency<IAdminManager>();

        await RunPausedAfterDatabase(
            () => Client.WaitPost(() => system.RequestPlayerDetails(userId)),
            () => Server.WaitPost(() => admins.DeAdmin(ServerSession!)),
            "the player details request");

        Assert.That(answers, Is.EqualTo(0), "a de-adminned admin is not sent player details that finished afterwards");
    }

    [Test]
    public async Task APlayersRequestPausedAtTheDatabaseIsNotAnsweredAfterDeAdmin()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);
        var before = _answers;
        var admins = Server.ResolveDependency<IAdminManager>();

        await RunPausedAfterDatabase(
            () => Client.WaitPost(() => Client.System<ClientMenuSystem>().RequestPlayers()),
            () => Server.WaitPost(() => admins.DeAdmin(ServerSession!)),
            "the players request");

        Assert.That(_answers - before, Is.EqualTo(0), "a de-adminned admin is not sent a players answer that finished afterwards");
    }

    [Test]
    public async Task APardonPausedAtTheDatabaseIsNotAppliedAfterDeAdmin()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);
        var id = await AddServerBan("race pardon");
        var system = Client.System<ClientMenuSystem>();
        var answers = 0;
        Action<KsAdminMenuPardonResultEvent> counter = _ => answers++;
        await Client.WaitPost(() => system.PardonAnswered += counter);
        AddCleanUp(() => Client.WaitPost(() => system.PardonAnswered -= counter));
        var admins = Server.ResolveDependency<IAdminManager>();

        await RunPausedAfterDatabase(
            () => Client.WaitPost(() => system.RequestPardon(id)),
            () => Server.WaitPost(() => admins.DeAdmin(ServerSession!)),
            "the pardon request");

        var ban = await Server.ResolveDependency<IServerDbManager>().GetBanAsync(id);
        Assert.That(ban!.Unban, Is.Null, "a de-adminned admin's pardon is not applied");
        Assert.That(answers, Is.EqualTo(0), "and nothing is said of it");
    }

    [Test]
    public void ABareNumberIsABanIdAndNotAnAddress()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerMenuSystem.TryParseAddressSearch("12", out _), Is.False, "12 parses as 0.0.0.12 but is a ban number");
            Assert.That(ServerMenuSystem.TryParseAddressSearch("12.5", out _), Is.False);
            Assert.That(ServerMenuSystem.TryParseAddressSearch("203.0.113.7", out var address), Is.True);
            Assert.That(address?.ToString(), Is.EqualTo("203.0.113.7"));
            Assert.That(ServerMenuSystem.TryParseAddressSearch("::1", out _), Is.True);
        });
    }

    [Test]
    public void APageFoundByAddressIsNotSentOnceTheAdminLosesPii()
    {
        // The flags are read again after the database answers, so these are the flags as they are by then.
        Assert.Multiple(() =>
        {
            Assert.That(ServerMenuSystem.MayBeSentBans(AdminFlags.Ban | AdminFlags.Pii, foundByAddress: true), Is.True);
            Assert.That(ServerMenuSystem.MayBeSentBans(AdminFlags.Ban, foundByAddress: true), Is.False, "Pii was revoked while the database worked");
            Assert.That(ServerMenuSystem.MayBeSentBans(AdminFlags.Ban, foundByAddress: false), Is.True, "a search that is no address needs no Pii");
            Assert.That(ServerMenuSystem.MayBeSentBans(AdminFlags.Pii, foundByAddress: true), Is.False, "and nothing is sent without Ban");
            Assert.That(ServerMenuSystem.MayBeSentBans(AdminFlags.None, foundByAddress: false), Is.False);
        });
    }

    private async Task<int> AddServerBan(string reason)
    {
        var ban = new BanDef(
            null,
            BanType.Server,
            [new NetUserId(Guid.NewGuid())],
            [],
            ImmutableArray<ImmutableTypedHwid>.Empty,
            DateTimeOffset.UtcNow.AddDays(-1),
            null,
            ImmutableArray<int>.Empty,
            TimeSpan.Zero,
            reason,
            NoteSeverity.None,
            null,
            null);
        return (await Server.ResolveDependency<IServerDbManager>().AddBanAsync(ban)).Id!.Value;
    }

    private static KsAdminBanQueryParams AllBans => new(null, null, KsAdminBanStatusFilter.All, 0);

    [Test]
    public async Task PardonsQueueUpToTheLimitAndTheRestAreDropped()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);
        var db = Server.ResolveDependency<IServerDbManager>();

        var ids = new List<int>();
        for (var i = 0; i < ServerMenuSystem.MaxQueuedActions + 6; i++)
            ids.Add(await AddServerBan($"flood {i}"));

        await Client.WaitPost(() =>
        {
            var system = Client.System<ClientMenuSystem>();
            foreach (var id in ids)
                system.RequestPardon(id);
        });

        // One runs at once and the limit queue behind it, each a gap after the last.
        var gapTicks = (int) Math.Ceiling(ServerMenuSystem.ActionMinGap.TotalSeconds * Server.ResolveDependency<IGameTiming>().TickRate);
        await Pair.RunTicksSync(gapTicks * (ids.Count + 2));

        var pardoned = 0;
        foreach (var id in ids)
        {
            if ((await db.GetBanAsync(id))!.Unban != null)
                pardoned++;
        }

        Assert.That(pardoned, Is.EqualTo(1 + ServerMenuSystem.MaxQueuedActions), "the running pardon and the queued ones happen, the flood past them does not");
    }

    [Test]
    public async Task APardonIsAnsweredWithWhatBecameOfIt()
    {
        await BecomeFullAdmin();
        await Pair.RunTicksSync(5);
        var id = await AddServerBan("to pardon");
        var system = Client.System<ClientMenuSystem>();
        var gapTicks = (int) Math.Ceiling(ServerMenuSystem.ActionMinGap.TotalSeconds * Server.ResolveDependency<IGameTiming>().TickRate) + 5;
        var answers = new List<KsAdminMenuPardonResult>();
        Action<KsAdminMenuPardonResultEvent> listener = answer => answers.Add(answer.Result);
        await Client.WaitPost(() => system.PardonAnswered += listener);
        AddCleanUp(() => Client.WaitPost(() => system.PardonAnswered -= listener));

        // A page asked for after a pardon, and answered before it, does not lose the pardon's answer.
        var paused = new TaskCompletionSource();
        var pauses = 0;
        var serverSystem = Server.System<ServerMenuSystem>();
        serverSystem.KsAfterDatabaseForTest = () => ++pauses == 1 ? paused.Task : Task.CompletedTask;
        AddCleanUp(() => Server.WaitPost(() => serverSystem.KsAfterDatabaseForTest = null));
        await Client.WaitPost(() => system.RequestPardon(id));
        for (var i = 0; i < 200 && pauses == 0; i++)
            await Pair.RunTicksSync(1);

        Assert.That(pauses, Is.EqualTo(1), "precondition: the pardon waits at the database");
        var before = system.LastBans;
        await Client.WaitPost(() => system.RequestBans(AllBans));
        await Pair.RunTicksSync(gapTicks);
        Assert.That(system.LastBans, Is.Not.SameAs(before), "precondition: a page is answered while the pardon waits");

        await Server.WaitPost(() => paused.SetResult());
        await Pair.RunTicksSync(gapTicks);
        Assert.That(answers, Is.EqualTo(new[] { KsAdminMenuPardonResult.Pardoned }), "the pardon's answer was lost to the newer page");

        await Client.WaitPost(() => system.RequestPardon(id));
        await Pair.RunTicksSync(gapTicks);
        await Client.WaitPost(() => system.RequestPardon(int.MaxValue));
        await Pair.RunTicksSync(gapTicks);
        Assert.That(answers.Skip(1), Is.EqualTo(new[] { KsAdminMenuPardonResult.AlreadyPardoned, KsAdminMenuPardonResult.NotFound }));
    }
}
