#nullable enable
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Database;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     What the Players page asks the database about accounts: remark counts that match what the admin notes window lists,
///         ban counts, the newest server ban, and nothing looked up that was not asked for.
/// </summary>
[TestOf(typeof(ServerDbBase))]
public sealed class KsAdminMenuPlayerRecordsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private IServerDbManager _db = default!;

    private async Task<Guid> AddAccount(string name, IPAddress? address = null, ImmutableTypedHwid? hwid = null)
    {
        var id = Guid.NewGuid();
        await _db.UpdatePlayerRecordAsync(new NetUserId(id), $"{name}{id.ToString("N")[..8]}", address ?? IPAddress.Loopback, hwid);
        return id;
    }

    private Task<int> AddBan(Guid player, string reason, DateTimeOffset banTime, DateTimeOffset? expires = null, BanType type = BanType.Server)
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
            reason,
            NoteSeverity.None,
            null,
            null,
            roles: type == BanType.Role ? [new BanRoleDef("Job", "Captain")] : null);

        return Task.Run(async () => (await _db.AddBanAsync(ban)).Id!.Value);
    }

    [Test]
    public async Task CountsMatchWhatTheNotesWindowLists()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var now = DateTimeOffset.UtcNow;
        var admin = await AddAccount("admin");
        var player = await AddAccount("subject");
        var quiet = await AddAccount("quiet");

        // Two notes count; a deleted one and an expired one do not.
        await _db.AddAdminNote(null, player, TimeSpan.Zero, "kept one", NoteSeverity.None, false, admin, now, null);
        await _db.AddAdminNote(null, player, TimeSpan.Zero, "kept two", NoteSeverity.Minor, true, admin, now, now.AddDays(3));
        var deletedNote = await _db.AddAdminNote(null, player, TimeSpan.Zero, "deleted", NoteSeverity.None, false, admin, now, null);
        await _db.DeleteAdminNote(deletedNote, admin, now);
        await _db.AddAdminNote(null, player, TimeSpan.Zero, "expired", NoteSeverity.None, false, admin, now.AddDays(-9), now.AddDays(-1));

        await _db.AddAdminWatchlist(null, player, TimeSpan.Zero, "watch", admin, now, null);
        var expiredWatchlist = await _db.AddAdminWatchlist(null, player, TimeSpan.Zero, "old watch", admin, now.AddDays(-9), now.AddDays(-1));
        Assert.That(expiredWatchlist, Is.Positive);

        await _db.AddAdminMessage(null, player, TimeSpan.Zero, "message", admin, now, null);
        var deletedMessage = await _db.AddAdminMessage(null, player, TimeSpan.Zero, "deleted message", admin, now, null);
        await _db.DeleteAdminMessage(deletedMessage, admin, now);

        var records = await _db.KsGetAdminMenuPlayerRecordsAsync([player, quiet], includeNotes: true, includeBans: false);

        Assert.Multiple(() =>
        {
            Assert.That(records[player].NotesCount, Is.EqualTo(2));
            Assert.That(records[player].WatchlistCount, Is.EqualTo(1));
            Assert.That(records[player].MessageCount, Is.EqualTo(1));
            Assert.That(records[quiet].NotesCount, Is.EqualTo(0));
            Assert.That(records[quiet].WatchlistCount, Is.EqualTo(0));
            Assert.That(records[quiet].MessageCount, Is.EqualTo(0));
            Assert.That(records[player].ServerBanCount, Is.Null, "bans were not asked for");
            Assert.That(records[player].HasActiveBan, Is.Null);
        });
    }

    [Test]
    public async Task BanFieldsAreTheAccountsOwnBans()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var now = DateTimeOffset.UtcNow;
        var player = await AddAccount("banned");
        var clean = await AddAccount("clean");

        await AddBan(player, "older reason", now.AddDays(-9), expires: now.AddDays(-5));
        var newer = await AddBan(player, "newer reason", now.AddDays(-2), expires: now.AddDays(-1));
        await AddBan(player, "role reason", now.AddHours(-1), type: BanType.Role);

        var records = await _db.KsGetAdminMenuPlayerRecordsAsync([player, clean], includeNotes: false, includeBans: true);
        var record = records[player];
        Assert.Multiple(() =>
        {
            Assert.That(record.ServerBanCount, Is.EqualTo(2));
            Assert.That(record.RoleBanCount, Is.EqualTo(1));
            Assert.That(record.LastBanId, Is.EqualTo(newer), "the newest server ban, not the newest ban");
            Assert.That(record.LastBanReason, Is.EqualTo("newer reason"));
            Assert.That(record.LastBanTime, Is.Not.Null.And.GreaterThan(now.UtcDateTime.AddDays(-3)).And.LessThan(now.UtcDateTime.AddDays(-1)));
            Assert.That(record.HasActiveBan, Is.False, "both server bans have run out");
            Assert.That(record.NotesCount, Is.Null, "notes were not asked for");

            Assert.That(records[clean].ServerBanCount, Is.EqualTo(0));
            Assert.That(records[clean].LastBanId, Is.Null);
            Assert.That(records[clean].HasActiveBan, Is.False);
        });

        await AddBan(player, "current reason", now.AddMinutes(-1));
        var after = (await _db.KsGetAdminMenuPlayerRecordsAsync([player], includeNotes: false, includeBans: true))[player];
        Assert.That(after.HasActiveBan, Is.True, "a ban with no end is active");
    }

    [Test]
    public async Task ABanThatOnlyCoversTheAddressOrTheHardwareIsCounted()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var now = DateTimeOffset.UtcNow;
        var address = IPAddress.Parse("203.0.113.88");
        var hwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(8, 8, 8, 1), HwidType.Modern);
        var byAddress = await AddAccount("byaddress", address);
        var byHwid = await AddAccount("byhwid", IPAddress.Parse("203.0.113.89"), hwid);
        var innocent = await AddAccount("innocent", IPAddress.Parse("203.0.113.90"));

        async Task<int> AddBanWith(IPAddress? bannedAddress, ImmutableTypedHwid? bannedHwid)
        {
            var ban = new BanDef(
                null,
                BanType.Server,
                [new NetUserId(Guid.NewGuid())],
                bannedAddress == null ? [] : [new(bannedAddress, 32)],
                bannedHwid is null ? ImmutableArray<ImmutableTypedHwid>.Empty : [bannedHwid],
                now.AddDays(-1),
                null,
                ImmutableArray<int>.Empty,
                TimeSpan.Zero,
                "evading",
                NoteSeverity.None,
                null,
                null);
            return (await _db.AddBanAsync(ban)).Id!.Value;
        }

        var addressBan = await AddBanWith(address, null);
        var hwidBan = await AddBanWith(null, hwid);

        var records = await _db.KsGetAdminMenuPlayerRecordsAsync([byAddress, byHwid, innocent], includeNotes: false, includeBans: true);
        Assert.Multiple(() =>
        {
            Assert.That(records[byAddress].ServerBanCount, Is.EqualTo(1), "a ban that covers the account's address");
            Assert.That(records[byAddress].LastBanId, Is.EqualTo(addressBan));
            Assert.That(records[byHwid].ServerBanCount, Is.EqualTo(1), "a ban that holds the account's hardware id");
            Assert.That(records[byHwid].LastBanId, Is.EqualTo(hwidBan));
            Assert.That(records[innocent].ServerBanCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task FirstSeenIsWhenTheAccountWasFirstRecorded()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var player = await AddAccount("fresh");
        var unknown = Guid.NewGuid();

        var records = await _db.KsGetAdminMenuPlayerRecordsAsync([player, unknown], includeNotes: true, includeBans: true);
        Assert.Multiple(() =>
        {
            Assert.That(records[player].FirstSeen, Is.Not.Null);
            Assert.That(records[player].FirstSeen!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(DateTime.UtcNow - records[player].FirstSeen!.Value, Is.LessThan(TimeSpan.FromMinutes(5)));
            Assert.That(records[player].LastSeenAddress, Is.EqualTo(IPAddress.Loopback));
            Assert.That(records[unknown].FirstSeen, Is.Null, "an account the database has never seen has no first-seen");
        });
    }

    [Test]
    public async Task SharedConnectionsAreOtherAccountsOnTheSameAddressOrHardware()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var sharedAddress = IPAddress.Parse("203.0.113.21");
        var sharedHwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(9, 8, 7, 6, 5), HwidType.Modern);
        var otherKindHwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(9, 8, 7, 6, 5), HwidType.Legacy);

        var subject = await AddAccount("subject", sharedAddress, sharedHwid);
        var sameAddress = await AddAccount("sameaddr", sharedAddress, new ImmutableTypedHwid(ImmutableArray.Create<byte>(1), HwidType.Modern));
        var sameHardware = await AddAccount("samehw", IPAddress.Parse("203.0.113.22"), sharedHwid);
        var sameBytesOtherKind = await AddAccount("otherkind", IPAddress.Parse("203.0.113.24"), otherKindHwid);
        var stranger = await AddAccount("stranger", IPAddress.Parse("203.0.113.23"), null);

        var records = await _db.KsGetAdminMenuPlayerRecordsAsync([subject, stranger], includeNotes: false, includeBans: false);

        Assert.Multiple(() =>
        {
            Assert.That(records[subject].SharedByAddress.Select(account => account.UserId), Is.EquivalentTo(new[] { sameAddress }),
                "an account that is not even online counts, and the account itself does not");
            Assert.That(records[subject].SharedByHwid.Select(account => account.UserId), Is.EquivalentTo(new[] { sameHardware }),
                "the same bytes of another kind of hardware id are not the same hardware");
            Assert.That(records[subject].SharedByAddress.Single().Name, Does.StartWith("sameaddr"), "names come with the ids");
            Assert.That(records[stranger].SharedByAddress, Is.Empty);
            Assert.That(records[stranger].SharedByHwid, Is.Empty);
            Assert.That(sameBytesOtherKind, Is.Not.EqualTo(Guid.Empty));
        });
    }

    [Test]
    public async Task ConnectionHistoryFindsAccountsThatSharedAnythingEver()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var oldAddress = IPAddress.Parse("203.0.113.31");
        var newAddress = IPAddress.Parse("203.0.113.32");
        var oldHwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(4, 4, 4), HwidType.Modern);
        var newHwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(5, 5, 5), HwidType.Modern);
        var otherKindHwid = new ImmutableTypedHwid(ImmutableArray.Create<byte>(4, 4, 4), HwidType.Legacy);

        async Task Connect(Guid id, string name, IPAddress address, ImmutableTypedHwid? hwid, ConnectionDenyReason? denied = null)
        {
            await _db.AddConnectionLogAsync(new NetUserId(id), name, address, hwid, 0f, denied, 0);
        }

        var subject = Guid.NewGuid();
        var oldNeighbour = Guid.NewGuid();
        var oldHardware = Guid.NewGuid();
        var denied = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        var otherKind = Guid.NewGuid();

        // The subject moved on from the old address and hardware, so a last-seen comparison would never find these.
        await Connect(subject, "subject", oldAddress, oldHwid);
        await Connect(subject, "subject", newAddress, newHwid);
        await Connect(oldNeighbour, "oldneighbour", oldAddress, null);
        await Connect(oldHardware, "oldhardware", IPAddress.Parse("203.0.113.40"), oldHwid);
        await Connect(denied, "denied", newAddress, null, ConnectionDenyReason.Ban);
        await Connect(stranger, "stranger", IPAddress.Parse("203.0.113.41"), null);
        await Connect(otherKind, "otherkind", IPAddress.Parse("203.0.113.42"), otherKindHwid);

        var connections = await _db.KsGetAdminMenuPlayerConnectionsAsync(subject);

        Assert.Multiple(() =>
        {
            Assert.That(connections.ByAddress.Select(account => account.UserId), Is.EquivalentTo(new[] { oldNeighbour, denied }),
                "an address used once long ago counts, and a refused connection is still a connection");
            Assert.That(connections.ByHwid.Select(account => account.UserId), Is.EquivalentTo(new[] { oldHardware }),
                "hardware used once long ago counts, other kinds of hardware id do not");
            Assert.That(connections.ByAddress.Single(account => account.UserId == oldNeighbour).Name, Is.EqualTo("oldneighbour"));
            Assert.That(connections.ByAddress.Concat(connections.ByHwid).Select(account => account.UserId), Does.Not.Contain(subject));
            Assert.That(connections.ByAddress.Concat(connections.ByHwid).Select(account => account.UserId), Does.Not.Contain(stranger));
        });

        var none = await _db.KsGetAdminMenuPlayerConnectionsAsync(Guid.NewGuid());
        Assert.That(none.ByAddress.Concat(none.ByHwid), Is.Empty, "an account with no history has no connections to share");
    }
}
