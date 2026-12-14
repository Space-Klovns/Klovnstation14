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
public sealed class KsAdminMenuPermissionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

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
        await Client.WaitPost(() => Client.System<ClientMenuSystem>().PlayersUpdated += () => _answers++);
    }

    [Test]
    public async Task AnAdminIsAnsweredWithTheRoundInfo()
    {
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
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
        await Server.WaitPost(() => admins.PromoteHost(ServerSession!));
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
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(5);

        var before = _answers;
        Assert.That(await Ask(5), Is.EqualTo(1), "five requests in one tick start one answer at once");

        await WaitOutTheGap();
        Assert.That(_answers - before, Is.EqualTo(2), "the other four collapse into one answer, after the gap, to the latest");
        Assert.That(Client.System<ClientMenuSystem>().LastPlayers, Is.Not.Null);

        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(1), "after the gap the server answers again");
    }

    /// <summary>
    ///     Makes the connected player an admin the way a real one is made: a row in the database, then a reload. The local
    ///         connection is not promoted to host on the way.
    /// </summary>
    private async Task BecomeAdminWith(AdminFlags flags)
    {
        await OverrideCVar(Side.Server, CCVars.ConsoleLoginLocal, false);

        var admin = new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(flags).Select(name => new AdminFlag { Flag = name }).ToList(),
        };
        await Server.ResolveDependency<IServerDbManager>().AddAdminAsync(admin);

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));

        // The reload waits on the database, off the game thread.
        for (var i = 0; i < 300 && admins.GetAdminData(ServerSession!) == null; i++)
            await Pair.RunTicksSync(1);

        Assert.That(admins.GetAdminData(ServerSession!)?.Flags, Is.EqualTo(flags), "the database admin was loaded with exactly those flags");
        await Pair.RunTicksSync(10);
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
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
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
        await Client.WaitPost(() => Client.System<ClientMenuSystem>().BansUpdated += () => _bansAnswers++);

        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Logs);
        Assert.That(await AskBans(), Is.EqualTo(0), "an admin without Ban is not told the bans");

        // The same account, given the flag.
        var db = Server.ResolveDependency<IServerDbManager>();
        await db.RemoveAdminAsync(ServerSession!.UserId);
        await db.AddAdminAsync(new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(AdminFlags.Admin | AdminFlags.Ban).Select(name => new AdminFlag { Flag = name }).ToList(),
        });
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().ReloadAdmin(ServerSession!));
        await Pair.RunTicksSync(30);

        await WaitOutTheBansGap();
        Assert.That(await AskBans(), Is.EqualTo(1), "with Ban the same request is answered");

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.DeAdmin(ServerSession!));
        await WaitOutTheBansGap();
        Assert.That(await AskBans(), Is.EqualTo(0), "a de-adminned admin is not answered");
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
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(5);
        var db = Server.ResolveDependency<IServerDbManager>();

        var ids = new List<int>();
        for (var i = 0; i < ServerMenuSystem.MaxQueuedActions + 6; i++)
            ids.Add(await AddServerBan($"flood {i}"));

        await Client.WaitPost(() =>
        {
            var system = Client.System<ClientMenuSystem>();
            foreach (var id in ids)
                system.RequestPardon(id, AllBans);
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
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(5);
        var id = await AddServerBan("to pardon");
        var system = Client.System<ClientMenuSystem>();
        var gapTicks = (int) Math.Ceiling(ServerMenuSystem.ActionMinGap.TotalSeconds * Server.ResolveDependency<IGameTiming>().TickRate) + 5;

        async Task<KsAdminMenuPardonResult?> Pardon(int banId)
        {
            await Client.WaitPost(() => system.RequestPardon(banId, AllBans));
            await Pair.RunTicksSync(gapTicks);
            return system.LastBans?.Pardon;
        }

        Assert.That(await Pardon(id), Is.EqualTo(KsAdminMenuPardonResult.Pardoned));
        Assert.That(await Pardon(id), Is.EqualTo(KsAdminMenuPardonResult.AlreadyPardoned));
        Assert.That(await Pardon(int.MaxValue), Is.EqualTo(KsAdminMenuPardonResult.NotFound));
    }
}
