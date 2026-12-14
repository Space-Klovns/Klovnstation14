#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Administration.AdminMenu;
using Content.Server.Database;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     The Bans page's database query: what it lists, in what order, how it pages, and what each filter and search keeps.
///         It runs on the tests' SQLite database, so every row is tagged and every query searches for the tag: nothing
///         another test left behind is counted.
/// </summary>
[TestOf(typeof(ServerDbBase))]
public sealed class KsAdminMenuBanQueryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const int PageSize = 5;

    private readonly string _tag = "kstag" + Guid.NewGuid().ToString("N")[..8];
    private IServerDbManager _db = default!;

    private async Task<(Guid Id, string Name)> AddAccount(string name)
    {
        var id = Guid.NewGuid();
        var uniqueName = $"{name}{_tag}";
        await _db.UpdatePlayerRecordAsync(new NetUserId(id), uniqueName, IPAddress.Loopback, null);
        return (id, uniqueName);
    }

    private async Task<int> AddBan(Guid player, string reason, DateTimeOffset banTime, Guid? admin, DateTimeOffset? expires = null, BanType type = BanType.Server)
    {
        var ban = new BanDef(
            null,
            type,
            [new NetUserId(player)],
            [],
            ImmutableArray<ImmutableTypedHwid>.Empty,
            banTime,
            expires,
            ImmutableArray<int>.Empty,
            TimeSpan.Zero,
            $"{reason} {_tag}",
            NoteSeverity.None,
            admin == null ? null : new NetUserId(admin.Value),
            null,
            roles: type == BanType.Role ? [new BanRoleDef("Job", "Captain")] : null);

        return (await _db.AddBanAsync(ban)).Id!.Value;
    }

    private Task<KsAdminBanPage> Query(string? search = null, Guid? user = null, KsAdminBanStatusFilter status = KsAdminBanStatusFilter.All, int page = 0)
    {
        // Every query is narrowed to this test's rows by their tag, unless it searches for something else of this test's.
        return _db.KsGetAdminMenuBansAsync(new KsAdminBanQuery(search ?? _tag, user, status, page, PageSize));
    }

    [Test]
    public async Task EachFilterAndSearchKeepsWhatItShould()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var now = DateTimeOffset.UtcNow;

        var admin = await AddAccount("adminone");
        var otherAdmin = await AddAccount("admintwo");
        var accountA = await AddAccount("playera");
        var accountB = await AddAccount("playerb");
        var accountC = await AddAccount("playerc");

        var active = await AddBan(accountA.Id, "alpha reason", now.AddDays(-5), admin.Id);
        var expired = await AddBan(accountB.Id, "bravo reason", now.AddDays(-4), otherAdmin.Id, expires: now.AddDays(-1));
        var pardoned = await AddBan(accountC.Id, "charlie reason", now.AddDays(-3), otherAdmin.Id, expires: now.AddDays(30));
        await _db.AddUnbanAsync(new UnbanDef(pardoned, new NetUserId(admin.Id), now.AddDays(-2)));
        await AddBan(accountA.Id, "role reason", now.AddDays(-2), admin.Id, type: BanType.Role);

        IEnumerable<int> Ids(KsAdminBanPage page) => page.Rows.Select(row => row.Id);

        var all = await Query();
        Assert.That(Ids(all), Is.EqualTo(new[] { pardoned, expired, active }), "newest first, and the role ban is not listed");
        Assert.That(all.Total, Is.EqualTo(3));

        Assert.That(Ids(await Query(status: KsAdminBanStatusFilter.Active)), Is.EqualTo(new[] { active }));
        Assert.That(Ids(await Query(status: KsAdminBanStatusFilter.Expired)), Is.EqualTo(new[] { expired }));
        Assert.That(Ids(await Query(status: KsAdminBanStatusFilter.Pardoned)), Is.EqualTo(new[] { pardoned }),
            "a pardoned ban that has not run out is pardoned, and is not active");

        Assert.That(Ids(await Query(user: accountA.Id)), Is.EqualTo(new[] { active }), "the user filter, with the role ban not listed");

        // The search matches a ban id, a user id, the reason, a player's name and the banning admin's name.
        Assert.That(Ids(await Query(search: expired.ToString())), Is.EqualTo(new[] { expired }), "by ban id");
        Assert.That(Ids(await Query(search: accountB.Id.ToString())), Is.EqualTo(new[] { expired }), "by user id");
        Assert.That(Ids(await Query(search: $"CHARLIE reason {_tag}")), Is.EqualTo(new[] { pardoned }), "by reason, ignoring case");
        Assert.That(Ids(await Query(search: accountA.Name.ToUpperInvariant())), Is.EqualTo(new[] { active }), "by player name, ignoring case");
        Assert.That(Ids(await Query(search: otherAdmin.Name)), Is.EqualTo(new[] { pardoned, expired }), "by the banning admin's name");
        Assert.That(Ids(await Query(search: "no-such-text-" + _tag)), Is.Empty);

        var pardonedRow = all.Rows[0];
        Assert.Multiple(() =>
        {
            Assert.That(pardonedRow.Players.Single().UserId, Is.EqualTo(accountC.Id));
            Assert.That(pardonedRow.Players.Single().Name, Is.EqualTo(accountC.Name));
            Assert.That(pardonedRow.BanningAdminName, Is.EqualTo(otherAdmin.Name));
            Assert.That(pardonedRow.Unban, Is.Not.Null);
            Assert.That(pardonedRow.Unban!.UnbanningAdminName, Is.EqualTo(admin.Name));
            Assert.That(pardonedRow.BanTime.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(pardonedRow.ExpirationTime, Is.Not.Null);
            Assert.That(all.Rows[2].ExpirationTime, Is.Null, "the permanent ban has no expiry");
            Assert.That(all.Rows[2].Unban, Is.Null);
        });
    }

    [Test]
    public async Task AReasonInAnotherAlphabetIsFoundIgnoringCase()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var account = await AddAccount("cyrillic");
        var ban = await AddBan(account.Id, "Гриф", DateTimeOffset.UtcNow.AddDays(-1), admin: null);

        var found = await Query(search: $"гриф {_tag}");
        Assert.That(found.Rows.Select(row => row.Id), Is.EqualTo(new[] { ban }), "SQLite lowers ASCII only, so this is matched in memory");
    }

    [Test]
    public async Task PagesAreWhatTheSizeSaysAndThePageIsKeptInRange()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var now = DateTimeOffset.UtcNow;
        var account = await AddAccount("pager");

        const int bans = PageSize * 2 + 2;
        var ids = new List<int>();
        for (var i = 0; i < bans; i++)
            ids.Add(await AddBan(account.Id, $"ban {i}", now.AddHours(-bans + i), admin: null));

        var newestFirst = Enumerable.Reverse(ids).ToList();

        var first = await Query(page: 0);
        var second = await Query(page: 1);
        var last = await Query(page: 2);
        Assert.Multiple(() =>
        {
            Assert.That(first.Total, Is.EqualTo(bans));
            Assert.That(first.Rows.Select(row => row.Id), Is.EqualTo(newestFirst.Take(PageSize)));
            Assert.That(second.Rows.Select(row => row.Id), Is.EqualTo(newestFirst.Skip(PageSize).Take(PageSize)));
            Assert.That(last.Rows.Select(row => row.Id), Is.EqualTo(newestFirst.Skip(PageSize * 2)));
            Assert.That(last.Rows, Has.Count.EqualTo(2), "the last page holds what is left");
        });

        var past = await Query(page: 99);
        var before = await Query(page: -4);
        Assert.Multiple(() =>
        {
            Assert.That(past.Page, Is.EqualTo(2), "a page past the end is the last");
            Assert.That(past.Rows.Select(row => row.Id), Is.EqualTo(last.Rows.Select(row => row.Id)));
            Assert.That(before.Page, Is.EqualTo(0));
            Assert.That(before.Rows.Select(row => row.Id), Is.EqualTo(first.Rows.Select(row => row.Id)));
        });
    }
}
