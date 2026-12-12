#nullable enable
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using System.Numerics;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ServerAnnouncementSystem = Content.Server._KS14.Announcements.KsAnnouncementSystem;

namespace Content.IntegrationTests.Tests._KS14.Announcements;

/// <summary>
///     The station-form announcement (mechanism test, with a caller of its own): it reaches the players on one map and
///         nobody else, and it arrives as a key with its arguments, not text, so each client formats it in its own
///         language.
/// </summary>
[TestFixture]
[TestOf(typeof(ServerAnnouncementSystem))]
public sealed class KsAnnouncementTest : GameTest
{
    private readonly EntProtoId _observer = "MobObserver";

    // Two real keys of the facility's announcements, with an argument and without.
    private const string SenderKey = "ks-extraction-announce-sender";
    private const string MessageKey = "ks-extraction-announce-purge-minutes";

    private const int Minutes = 3;
    private const string Russian = "ru-RU";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private KsAnnouncementProbeSystem Probe => Client.System<KsAnnouncementProbeSystem>();

    private EntityUid MakeMap()
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        return mapSystem.CreateMap();
    }

    private async Task PutPlayerOn(EntityUid mapUid)
    {
        await Server.WaitPost(() =>
        {
            var actor = SEntMan.SpawnEntity(_observer, new EntityCoordinates(mapUid, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
    }

    private async Task Announce(EntityUid mapUid)
    {
        await Server.WaitPost(() => Server.System<ServerAnnouncementSystem>().AnnounceOnMap(
            mapUid, SenderKey, KsPopupMessage.Create(MessageKey, ("minutes", Minutes)), sound: null));
        await Pair.RunTicksSync(5);
    }

    [Test]
    public async Task OnlyThePlayersOnTheMapHearIt()
    {
        var mapA = EntityUid.Invalid;
        var mapB = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            mapA = MakeMap();
            mapB = MakeMap();
        });

        await PutPlayerOn(mapB);
        await Client.WaitPost(() => Probe.Records.Clear());
        await Announce(mapA);
        await Client.WaitAssertion(() => Assert.That(Probe.Records, Is.Empty, "a player on another map should not hear it"));

        await PutPlayerOn(mapA);
        await Announce(mapA);
        await Client.WaitAssertion(() => Assert.That(Probe.Records, Has.Count.EqualTo(1), "a player on the map should hear it once"));
    }

    [Test]
    public async Task ArrivesAsKeysAndFollowsTheClientsLanguage()
    {
        EntityUid mapUid = default;
        await Server.WaitPost(() => mapUid = MakeMap());
        await PutPlayerOn(mapUid);

        string english = "", russian = "", russianSender = "";
        await Client.WaitPost(() =>
        {
            Probe.Records.Clear();
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, Russian);
            var loc = Client.ResolveDependency<ILocalizationManager>();
            russian = loc.GetString(MessageKey, ("minutes", Minutes));
            russianSender = loc.GetString(SenderKey);
        });
        await Server.WaitPost(() => english = Server.ResolveDependency<ILocalizationManager>().GetString(MessageKey, ("minutes", Minutes)));
        Assert.That(russian, Is.Not.EqualTo(english), "precondition: the two languages differ");
        Assert.That(russian, Does.Match("[А-Яа-яЁё]"), "precondition: the client's language is Russian");

        await Announce(mapUid);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Probe.Records, Has.Count.EqualTo(1));
            var record = Probe.Records[0];
            Assert.That(record.Message.Id, Is.EqualTo(MessageKey), "the server should send the key, not text");
            Assert.That(record.Message.Arguments!["minutes"], Is.EqualTo(Minutes));
            Assert.That(record.Sender!.Id, Is.EqualTo(SenderKey));

            var history = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
            var line = history.Last().Msg;
            Assert.That(line.Message, Is.EqualTo(russian), "the client should format the line in its own language");
            Assert.That(line.WrappedMessage, Does.Contain(russianSender).And.Contain(russian));
        });
    }

    /// <summary>
    ///     The plain form: no sender and no header, only the line, in the client's language, in the colour sent.
    /// </summary>
    [Test]
    public async Task PlainLineHasNoHeaderAndFollowsTheClientsLanguage()
    {
        EntityUid mapUid = default;
        await Server.WaitPost(() => mapUid = MakeMap());
        await PutPlayerOn(mapUid);

        var color = Robust.Shared.Maths.Color.Gold;
        string russian = "", russianSender = "";
        await Client.WaitPost(() =>
        {
            Probe.Records.Clear();
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, Russian);
            var loc = Client.ResolveDependency<ILocalizationManager>();
            russian = loc.GetString(MessageKey, ("minutes", Minutes));
            russianSender = loc.GetString(SenderKey);
        });

        await Server.WaitPost(() => Server.System<ServerAnnouncementSystem>().AnnounceLine(
            Robust.Shared.Player.Filter.Broadcast(), KsPopupMessage.Create(MessageKey, ("minutes", Minutes)), sound: null, color: color));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Probe.Records, Has.Count.EqualTo(1));
            Assert.That(Probe.Records[0].Sender, Is.Null, "a plain line names no sender");

            var line = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History.Last().Msg;
            Assert.That(line.Message, Is.EqualTo(russian), "the client should format the line in its own language");
            Assert.That(line.WrappedMessage, Is.EqualTo(russian), "only the line, with no header and no sender");
            Assert.That(line.WrappedMessage, Does.Not.Contain(russianSender));
            Assert.That(line.WrappedMessage, Does.Not.Contain("Announcement"));
            Assert.That(line.MessageColorOverride, Is.EqualTo(color));
        });
    }
}
