#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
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
}
