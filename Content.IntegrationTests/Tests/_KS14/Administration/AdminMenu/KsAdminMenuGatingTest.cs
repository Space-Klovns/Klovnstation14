#nullable enable
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using Content.Server._KS14.Administration.AdminMenu;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     What the Players page's server half sends an admin depends on that admin's flags, and a field the flags do not cover is
///         absent from the message, not merely hidden by the client.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAdminMenuSystem))]
public sealed class KsAdminMenuGatingTest
{
    private static readonly NetUserId Account = new(Guid.NewGuid());
    private static readonly IPAddress SecretAddress = IPAddress.Parse("203.0.113.7");
    private static readonly ImmutableTypedHwid SecretHwid = new(ImmutableArray.Create<byte>(1, 2, 3, 4), HwidType.Modern);

    private static KsAdminPlayerRecord FullRecord()
    {
        return new KsAdminPlayerRecord(
            Account.UserId,
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            SecretAddress,
            SecretHwid,
            NotesCount: 3,
            WatchlistCount: 1,
            MessageCount: 2,
            ServerBanCount: 4,
            RoleBanCount: 5,
            LastBanId: 77,
            LastBanReason: "griefing",
            LastBanTime: new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
            HasActiveBan: true,
            SharedByAddress: [new KsAdminAccount(Guid.NewGuid(), "alt-one")],
            SharedByHwid: [new KsAdminAccount(Guid.NewGuid(), "alt-two"), new KsAdminAccount(Guid.NewGuid(), "alt-three")]);
    }

    private static KsAdminMenuPlayerExtras Build(AdminFlags flags, bool canViewNotes = true, KsAdminPlayerRecord? record = null)
    {
        var live = new KsAdminMenuSystem.KsAdminLiveConnection(TimeSpan.FromMinutes(5), IPAddress.Parse("198.51.100.9"), SecretHwid);
        return KsAdminMenuSystem.BuildPlayerExtras(Account, record ?? FullRecord(), live, flags, canViewNotes);
    }

    [Test]
    public void WithoutPiiNoAddressHardwareIdOrLinkedNamesAreSent()
    {
        var extras = Build(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.ViewNotes);

        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.Null);
            Assert.That(extras.Hwid, Is.Null);
            Assert.That(extras.SharedWith, Is.Null, "the names behind a shared connection are as private as the address");
            Assert.That(extras.SharedAddressCount, Is.EqualTo(1), "the flag itself is for every admin");
            Assert.That(extras.SharedHwidCount, Is.EqualTo(2));
            Assert.That(extras.FirstSeen, Is.Not.Null);
            Assert.That(extras.ConnectedFor, Is.EqualTo(TimeSpan.FromMinutes(5)));
        });
    }

    [Test]
    public void WithPiiTheLiveAddressAndNamesAreSent()
    {
        var extras = Build(AdminFlags.Admin | AdminFlags.Pii);

        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.EqualTo("198.51.100.9"), "the live address wins over the last one saved");
            Assert.That(extras.Hwid, Is.EqualTo(SecretHwid.ToString()));
            Assert.That(extras.SharedWith, Is.EquivalentTo(new[] { "alt-one", "alt-two", "alt-three" }));
        });
    }

    [Test]
    public void AnOfflinePlayerShowsTheLastAddressTheDatabaseSaw()
    {
        var offline = new KsAdminMenuSystem.KsAdminLiveConnection(null, null, null);
        var extras = KsAdminMenuSystem.BuildPlayerExtras(Account, FullRecord(), offline, AdminFlags.Admin | AdminFlags.Pii, canViewNotes: false);

        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.EqualTo(SecretAddress.ToString()));
            Assert.That(extras.ConnectedFor, Is.Null);
        });
    }

    [Test]
    public void WithoutBanNoBanFieldIsSent()
    {
        var extras = Build(AdminFlags.Admin | AdminFlags.Pii | AdminFlags.ViewNotes);

        Assert.Multiple(() =>
        {
            Assert.That(extras.ServerBanCount, Is.Null);
            Assert.That(extras.RoleBanCount, Is.Null);
            Assert.That(extras.LastBanId, Is.Null);
            Assert.That(extras.LastBanReason, Is.Null, "a ban reason is private to those who may see bans");
            Assert.That(extras.LastBanTime, Is.Null);
            Assert.That(extras.HasActiveBan, Is.Null);
            Assert.That(extras.NotesCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void WithBanTheBanFieldsAreSent()
    {
        var extras = Build(AdminFlags.Admin | AdminFlags.Ban);

        Assert.Multiple(() =>
        {
            Assert.That(extras.ServerBanCount, Is.EqualTo(4));
            Assert.That(extras.RoleBanCount, Is.EqualTo(5));
            Assert.That(extras.LastBanId, Is.EqualTo(77));
            Assert.That(extras.LastBanReason, Is.EqualTo("griefing"));
            Assert.That(extras.HasActiveBan, Is.True);
        });
    }

    [Test]
    public void WithoutTheRightToViewNotesNoNoteCountIsSent()
    {
        // Having the Ban flag or Pii does not open the notes: the notes manager decides separately.
        var extras = Build(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii, canViewNotes: false);

        Assert.Multiple(() =>
        {
            Assert.That(extras.NotesCount, Is.Null);
            Assert.That(extras.WatchlistCount, Is.Null);
            Assert.That(extras.MessageCount, Is.Null);
        });
    }

    [Test]
    public void AnAdminWithOnlyTheMenuFlagGetsOnlyWhatEveryAdminMay()
    {
        var extras = Build(AdminFlags.Admin, canViewNotes: false);

        Assert.Multiple(() =>
        {
            Assert.That(extras.Address, Is.Null);
            Assert.That(extras.Hwid, Is.Null);
            Assert.That(extras.SharedWith, Is.Null);
            Assert.That(extras.NotesCount, Is.Null);
            Assert.That(extras.ServerBanCount, Is.Null);
            Assert.That(extras.LastBanReason, Is.Null);
        });
    }

    [Test]
    public void ALongBanReasonAndManyLinkedNamesAreCut()
    {
        var shared = Enumerable.Range(0, 40).Select(i => new KsAdminAccount(Guid.NewGuid(), $"alt{i}")).ToList();
        var record = FullRecord() with { LastBanReason = new string('x', 5000), SharedByAddress = shared };
        var extras = Build(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii, record: record);

        Assert.Multiple(() =>
        {
            Assert.That(extras.LastBanReason!.Length, Is.EqualTo(KsAdminMenuSystem.MaxReasonLength));
            Assert.That(extras.SharedWith!.Count, Is.EqualTo(KsAdminMenuSystem.MaxSharedNames));
            Assert.That(extras.SharedAddressCount, Is.EqualTo(40), "the count stays whole");
        });
    }

    [Test]
    public void ACommonSharedNameIsNotListedTwice()
    {
        var alt = new KsAdminAccount(Guid.NewGuid(), "alt-both");
        var record = FullRecord() with { SharedByAddress = [alt], SharedByHwid = [alt] };
        var extras = Build(AdminFlags.Admin | AdminFlags.Pii, record: record);

        Assert.That(extras.SharedWith, Is.EqualTo(new[] { "alt-both" }));
    }

    [Test]
    public void ConnectionDetailsNameAccountsOnlyWithPii()
    {
        var connections = new KsAdminPlayerConnections(
            [new KsAdminAccount(Guid.NewGuid(), "alt-one")],
            [new KsAdminAccount(Guid.NewGuid(), "alt-two"), new KsAdminAccount(Guid.NewGuid(), null)]);

        var without = KsAdminMenuSystem.BuildPlayerDetails(Account, connections, AdminFlags.Admin | AdminFlags.Ban);
        var with = KsAdminMenuSystem.BuildPlayerDetails(Account, connections, AdminFlags.Admin | AdminFlags.Pii);

        Assert.Multiple(() =>
        {
            Assert.That(without.AddressCount, Is.EqualTo(1));
            Assert.That(without.HwidCount, Is.EqualTo(2));
            Assert.That(without.AddressNames, Is.Null, "names are as private as the address");
            Assert.That(without.HwidNames, Is.Null);
            Assert.That(with.AddressNames, Is.EquivalentTo(new[] { "alt-one" }));
            Assert.That(with.HwidNames, Has.Count.EqualTo(2));
        });
    }

    private static KsAdminBanRecord BanRecord()
    {
        return new KsAdminBanRecord(
            12,
            new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc),
            null,
            "griefing",
            [new KsAdminAccount(Account.UserId, "banned-name")],
            Guid.NewGuid(),
            "admin-name",
            null,
            [(SecretAddress, 24)],
            [SecretHwid],
            [9]);
    }

    [Test]
    public void ABanShowsItsAddressAndHardwareIdOnlyWithPii()
    {
        var withPii = KsAdminMenuSystem.BuildBanEntry(BanRecord(), AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii);
        var without = KsAdminMenuSystem.BuildBanEntry(BanRecord(), AdminFlags.Admin | AdminFlags.Ban);

        Assert.Multiple(() =>
        {
            Assert.That(withPii.Ban.Addresses.Single().address, Is.EqualTo(SecretAddress.ToString()));
            Assert.That(withPii.Ban.HWIds.Single(), Is.EqualTo(SecretHwid.ToString()));

            Assert.That(without.Ban.Addresses.Single().address, Is.EqualTo(KsAdminMenuSystem.HiddenIdentifier));
            Assert.That(without.Ban.HWIds.Single(), Is.EqualTo(KsAdminMenuSystem.HiddenIdentifier));
            Assert.That(without.Ban.Addresses.Single().address, Does.Not.Contain(SecretAddress.ToString()));

            // The rest of the ban is the same for both.
            Assert.That(without.Ban.Id, Is.EqualTo(12));
            Assert.That(without.Ban.Reason, Is.EqualTo("griefing"));
            Assert.That(without.Players.Single().Name, Is.EqualTo("banned-name"));
            Assert.That(without.RoundId, Is.EqualTo(9));
        });
    }

    [Test]
    public void ABareNumberIsABanIdAndNotAnAddress()
    {
        Assert.Multiple(() =>
        {
            Assert.That(KsAdminMenuSystem.TryParseAddressSearch("12", out _), Is.False, "12 parses as 0.0.0.12 but is a ban number");
            Assert.That(KsAdminMenuSystem.TryParseAddressSearch("12.5", out _), Is.False);
            Assert.That(KsAdminMenuSystem.TryParseAddressSearch("203.0.113.7", out var address), Is.True);
            Assert.That(address?.ToString(), Is.EqualTo("203.0.113.7"));
            Assert.That(KsAdminMenuSystem.TryParseAddressSearch("::1", out _), Is.True);
        });
    }

    [Test]
    public void APageFoundByAddressIsNotSentOnceTheAdminLosesPii()
    {
        // The flags are read again after the database answers, so these are the flags as they are by then.
        Assert.Multiple(() =>
        {
            Assert.That(KsAdminMenuSystem.MayBeSentBans(AdminFlags.Ban | AdminFlags.Pii, foundByAddress: true), Is.True);
            Assert.That(KsAdminMenuSystem.MayBeSentBans(AdminFlags.Ban, foundByAddress: true), Is.False, "Pii was revoked while the database worked");
            Assert.That(KsAdminMenuSystem.MayBeSentBans(AdminFlags.Ban, foundByAddress: false), Is.True, "a search that is no address needs no Pii");
            Assert.That(KsAdminMenuSystem.MayBeSentBans(AdminFlags.Pii, foundByAddress: true), Is.False, "and nothing is sent without Ban");
            Assert.That(KsAdminMenuSystem.MayBeSentBans(AdminFlags.None, foundByAddress: false), Is.False);
        });
    }
}
