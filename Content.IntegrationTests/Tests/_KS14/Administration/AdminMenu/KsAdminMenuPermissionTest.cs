#nullable enable
using System.Threading.Tasks;
using ClientMenuSystem = Content.Client._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using Content.IntegrationTests.Fixtures;
using ServerMenuSystem = Content.Server._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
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

        var round = Client.System<ClientMenuSystem>().LastPlayers!.Round;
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

        Assert.That(await Ask(5), Is.EqualTo(1), "five requests in one tick are one answer");

        await WaitOutTheGap();
        Assert.That(await Ask(1), Is.EqualTo(1), "after the gap the server answers again");
    }
}
