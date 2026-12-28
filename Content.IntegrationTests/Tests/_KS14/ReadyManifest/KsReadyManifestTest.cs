#nullable enable
using System.Linq;
using Content.Client._KS14.ReadyManifest.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.ReadyManifest;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.ReadyManifest;

/// <summary>
///     Who readied for what is for the lobby to see, whatever a client asks for.
/// </summary>
[TestFixture]
[TestOf(typeof(ReadyManifestSystem))]
public sealed class KsReadyManifestTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, InLobby = true, Dirty = true };

    [Test]
    public async Task TheManifestIsOnlyShownInTheLobby()
    {
        await OverrideCVar(Side.Server, CCVars.CrewManifestWithoutEntity, true);

        await Request();
        Assert.That(await WindowIsOpen(), "the manifest does not open in the lobby");

        await Server.WaitPost(() => Server.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(10);
        Assert.That(await WindowIsOpen(), Is.False, "precondition: the round's start closes it");

        await Request();
        Assert.That(await WindowIsOpen(), Is.False, "the server sent the manifest in the middle of a round");
    }

    private async Task Request()
    {
        await Client.WaitPost(() => Client.System<Content.Client._KS14.ReadyManifest.ReadyManifestSystem>().RequestReadyManifest());
        await Pair.RunTicksSync(10);
    }

    private async Task<bool> WindowIsOpen()
    {
        var open = false;
        await Client.WaitPost(() => open = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ReadyManifestUi>().Any());
        return open;
    }
}
