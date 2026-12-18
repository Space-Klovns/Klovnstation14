#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Validating option picks, and what a host change does to picks that depended on it.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameOptionsSystem))]
public sealed class KsMinigameOptionsTest : KsMinigameTestBase
{
    [Test]
    public async Task PicksOutsideTheListedOptionsAreRefused()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);

            AssertRefused(Lobbies.SetSetting(sessions[0], "nonsense", "a"), KsMinigameRefusals.UnknownOption);
            AssertRefused(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "c"), KsMinigameRefusals.InvalidValue);
            // A player option is not a host option, and the reverse.
            AssertRefused(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.KitOption, "k1"), KsMinigameRefusals.UnknownOption);
            AssertRefused(Lobbies.SetChoice(sessions[1], KsTestMinigameSystem.ModeOption, "a"), KsMinigameRefusals.UnknownOption);
            AssertRefused(Lobbies.SetChoice(sessions[1], KsTestMinigameSystem.KitOption, "k3"), KsMinigameRefusals.InvalidValue);
            // "size" does not allow random.
            AssertRefused(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.SizeOption, null), KsMinigameRefusals.InvalidValue);

            Assert.That(Options.GetSetting(lobby, KsTestMinigameSystem.ModeOption), Is.Null);
            Assert.That(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "a"), Is.Null);
            Assert.That(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, null), Is.Null);
            Assert.That(Options.GetSetting(lobby, KsTestMinigameSystem.ModeOption), Is.Null);
        });
    }

    [Test]
    public async Task ChangingAHostSettingTurnsAnInvalidatedPlayerChoiceBackToRandom()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "a");
            Assert.That(Lobbies.SetChoice(sessions[1], KsTestMinigameSystem.KitOption, "k1"), Is.Null);
            Assert.That(Options.GetChoice(lobby, sessions[1].UserId, KsTestMinigameSystem.KitOption), Is.EqualTo("k1"));

            // Mode "b" offers only k3.
            Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "b");
            Assert.That(Options.GetChoice(lobby, sessions[1].UserId, KsTestMinigameSystem.KitOption), Is.Null);

            Lobbies.SetChoice(sessions[1], KsTestMinigameSystem.KitOption, "k3");
            Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "a");
            Assert.That(Options.GetChoice(lobby, sessions[1].UserId, KsTestMinigameSystem.KitOption), Is.Null);
        });
    }

    [Test]
    public async Task ASettingThatLeavesTooManyPlayersForTheLimitIsRefusedAndChangesNothing()
    {
        var sessions = await GhostSessions(3);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.Join(sessions[2], lobby.Comp.Id);
            Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.SizeOption, "big");

            AssertRefused(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.SizeOption, KsTestMinigameSystem.SmallSize), KsMinigameRefusals.LimitExceeded);
            Assert.That(Options.GetSetting(lobby, KsTestMinigameSystem.SizeOption), Is.EqualTo("big"));
            Assert.That(Options.GetLimits(lobby).Max, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task UnlimitedByDefault()
    {
        var sessions = await GhostSessions(6);
        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.Create(sessions[0], UnlimitedMinigame, out var lobby), Is.Null);
            Assert.That(Options.GetLimits(lobby).Max, Is.EqualTo(KsMinigamePrototype.UnlimitedPlayers));

            foreach (var session in sessions.Skip(1))
                Assert.That(Lobbies.Join(session, lobby.Comp.Id), Is.Null, "a lobby with no cap never fills");
        });
    }

    [Test]
    public async Task HostCapLimitsJoins()
    {
        var sessions = await GhostSessions(5);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            var proto = Server.ProtoMan.Index(TestMinigame);
            var cap = proto.PlayerLimits.First(n => n >= proto.MinPlayers + 2);
            var below = proto.PlayerLimits.First(n => n < cap);

            Assert.That(Lobbies.SetSetting(sessions[0], KsMinigameOptionsSystem.PlayerLimitOption, cap.ToString()), Is.Null);
            Assert.That(Options.GetLimits(lobby).Max, Is.EqualTo(cap));

            for (var i = 1; i < cap; i++)
                Assert.That(Lobbies.Join(sessions[i], lobby.Comp.Id), Is.Null);

            AssertRefused(Lobbies.Join(sessions[cap], lobby.Comp.Id), KsMinigameRefusals.Full);

            AssertRefused(Lobbies.SetSetting(sessions[0], KsMinigameOptionsSystem.PlayerLimitOption, below.ToString()), KsMinigameRefusals.LimitExceeded);
            Assert.That(Options.GetLimits(lobby).Max, Is.EqualTo(cap), "the cap is unchanged");
        });
    }

    [Test]
    public async Task PlayerLimitOptionListsNoLimitFirst()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            var option = Options.GetOptions(lobby).First(entry => entry.Id == KsMinigameOptionsSystem.PlayerLimitOption);
            Assert.That(option.AllowRandom, Is.False);
            Assert.That(option.Choices[0].Value, Is.EqualTo("0"), "no limit is the first choice");
        });
    }
}
