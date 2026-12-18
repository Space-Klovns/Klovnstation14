#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames.Notice;
using Content.Shared._KS14.Minigames.Notice;
using NUnit.Framework;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Ghosts are told when any minigame lobby opens, and the notice's links go through the window's checks.</summary>
[TestFixture]
public sealed class KsMinigameNoticeTest : KsMinigameTestBase
{
    private const string NoticeSoundPath = "/Audio/_KS14/GhostSounds/ghost2.ogg";

    private KsMinigameNoticeSystem ClientNotice => CEntMan.System<KsMinigameNoticeSystem>();

    private int Sounds => SEntMan.AllComponents<AudioComponent>().Count(pair => pair.Component.FileName == NoticeSoundPath);

    /// <summary>
    ///     Ghost sessions that stay ghosts: the round spawns each dummy into a body a few ticks after it connects, which
    ///         would take it out of its lobby, so wait for that and make them ghosts again.
    /// </summary>
    private async Task<System.Collections.Generic.List<Robust.Shared.Player.ICommonSession>> SettledGhostSessions(int count)
    {
        var sessions = await GhostSessions(count);
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });
        return sessions;
    }

    [Test]
    public async Task OpeningALobbyTellsGhostsWithASoundAndAChatLine()
    {
        var sessions = await GhostSessions(2);
        var soundsBefore = await OnServer(() => Sounds);
        var noticesBefore = ClientNotice.ReceivedCount;

        await Server.WaitPost(() => CreateLobby(sessions[1]));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() => Assert.That(Sounds, Is.GreaterThan(soundsBefore), "the sound is played"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientNotice.ReceivedCount, Is.EqualTo(noticesBefore + 1), "the chat line arrives");
            Assert.That(FormattedMessage.TryFromMarkup(ClientNotice.LastWrappedMessage, out _), Is.True, "as valid markup");
            Assert.That(ClientNotice.LastWrappedMessage, Does.Contain(KsMinigameNoticeTag.TagName));
        });
    }

    [Test]
    public async Task JoinRequestJoinsThroughTheWindowsChecks()
    {
        var sessions = await SettledGhostSessions(2);
        var lobby = await OnServer(() => CreateLobby(sessions[1]));

        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsMinigameNoticeJoinRequestEvent(lobby.Comp.Id)));
        await Pair.RunTicksSync(8);

        await Server.WaitAssertion(() => Assert.That(Lobbies.TryGetLobbyOf(sessions[0].UserId, out _), Is.True, "the ghost joined"));
    }

    [Test]
    public async Task JoinRequestIsRefusedForANonGhostAndForAMissingLobby()
    {
        var sessions = await SettledGhostSessions(2);
        var lobby = await OnServer(() => CreateLobby(sessions[1]));

        await Server.WaitPost(() => Attach(sessions[0], ghost: false));
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsMinigameNoticeJoinRequestEvent(lobby.Comp.Id)));
        await Pair.RunTicksSync(8);
        Assert.That(await OnServer(() => Lobbies.TryGetLobbyOf(sessions[0].UserId, out _)), Is.False, "a non-ghost cannot join");

        await Server.WaitPost(() => Attach(sessions[0], ghost: true));
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsMinigameNoticeJoinRequestEvent(lobby.Comp.Id + 1000)));
        await Pair.RunTicksSync(8);
        Assert.That(await OnServer(() => Lobbies.TryGetLobbyOf(sessions[0].UserId, out _)), Is.False, "a missing lobby is not joined");

        // The control: the same request for the real lobby is acted on, so the refusals above were decisions.
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsMinigameNoticeJoinRequestEvent(lobby.Comp.Id)));
        await Pair.RunTicksSync(8);
        Assert.That(await OnServer(() => Lobbies.TryGetLobbyOf(sessions[0].UserId, out _)), Is.True, "a ghost joins an existing lobby");
    }
}
