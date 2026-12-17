using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Localization;
using Robust.Shared.Player;
using Robust.UnitTesting.Pool;
using ClientAnnouncementSystem = Content.Client._KS14.Avaria.KsAvariaAnnouncementSystem;
using ServerAnnouncementSystem = Content.Server._KS14.Avaria.KsAvariaAnnouncementSystem;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaAnnouncementTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    private const string Message = "ks-avaria-fire-malfunction-announcement";

    [TestCase("en-US")]
    [TestCase("ru-RU")]
    public async Task AnnouncementUsesRecipientsLanguage(string culture)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, culture));
        var count = CEntMan.System<ClientAnnouncementSystem>().ReceivedCount;
        var serverText = string.Empty;
        await Server.WaitPost(() =>
        {
            serverText = Server.ResolveDependency<ILocalizationManager>().GetString(Message);
            SEntMan.System<ServerAnnouncementSystem>().Announce(Message, Filter.SinglePlayer(ServerSession!));
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var client = CEntMan.System<ClientAnnouncementSystem>();
            Assert.That(client.ReceivedCount, Is.EqualTo(count + 1));
            Assert.That(client.LastMessage, Is.EqualTo(Client.ResolveDependency<ILocalizationManager>().GetString(Message)));
            if (culture == "ru-RU")
                Assert.That(client.LastMessage, Is.Not.EqualTo(serverText));
        });
    }
}
