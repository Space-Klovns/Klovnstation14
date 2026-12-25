using System.Threading.Tasks;
using Content.Client._KS14.LobbyView;
using Content.Client.Lobby;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.LobbyView;
using Robust.Client.State;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Lobby;

/// <summary>
///     The lobby shows the view entity's camera whenever there is an unpaused one. Leaving PVS pauses an entity on the
///         client, so pausing it here stands for that as well as for a paused map.
/// </summary>
[TestOf(typeof(KsLobbyViewSystem))]
public sealed class KsLobbyViewTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, InLobby = true, Dirty = true };

    [Test]
    public async Task TheViewComesBackAfterAPause()
    {
        EntityUid viewUid = default;
        await Client.WaitPost(() =>
        {
            viewUid = Client.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            Client.EntMan.AddComponent<EyeComponent>(viewUid);
            Client.EntMan.AddComponent<KsLobbyViewComponent>(viewUid);
        });
        await AssertShown(true, "The lobby should show the view.");

        await SetPaused(viewUid, true);
        await AssertShown(false, "A paused view should give way to the lobby art.");

        await SetPaused(viewUid, false);
        await AssertShown(true, "The view should come back once unpaused.");

        await Client.WaitPost(() => Client.EntMan.DeleteEntity(viewUid));
        await AssertShown(false, "A deleted view should give way to the lobby art.");
    }

    private async Task SetPaused(EntityUid uid, bool paused)
    {
        await Client.WaitPost(() => Client.System<MetaDataSystem>().SetEntityPaused(uid, paused));
    }

    private async Task AssertShown(bool shown, string message)
    {
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            var lobby = ((LobbyState)Client.Resolve<IStateManager>().CurrentState).Lobby!;
            Assert.That(lobby.KsViewport.VisibleInTree, Is.EqualTo(shown), message);
        });
    }
}
