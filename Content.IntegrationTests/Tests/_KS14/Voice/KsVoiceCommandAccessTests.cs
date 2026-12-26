using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction;
using Content.Server._KS14.Voice;
using Content.Server.Administration.Managers;
using Robust.Client.Console;
using Robust.Server.Console;
using Robust.Shared.Console;

namespace Content.IntegrationTests.Tests._KS14.Voice;

/// <summary>
///     Who may run the voice commands: the moderation commands are locked to moderators, and the player commands
///         that open the voice page are open to everyone. Also that a mute can be lifted once its player has left.
/// </summary>
public sealed class KsVoiceCommandAccessTests : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly string[] ModeratorCommands = ["vcmute", "vcunmute", "vcmutes"];
    private static readonly string[] PlayerCommands = ["voicechat", "voicelink"];

    [Test]
    public async Task ModerationCommandsAreLockedForPlayers()
    {
        var player = await Server.AddDummySession();
        var conGroupController = Server.ResolveDependency<IConGroupController>();

        await Server.WaitAssertion(() =>
        {
            foreach (var command in ModeratorCommands)
            {
                Assert.That(conGroupController.CanCommand(player, command), Is.False,
                    $"a player without admin rights must not be able to run {command}");
                Assert.That(conGroupController.CanCommand(ServerSession!, command), Is.True,
                    $"an admin must be able to run {command}");
            }
        });
    }

    [Test]
    public async Task AMuteIsListedByNameAndLiftedAfterThePlayerLeft([Values] bool byUserId)
    {
        var player = await Server.AddDummySession("KsVoiceMutedPlayer");
        await Server.WaitPost(() =>
            Server.System<KsVoiceSystem>().Mute(player.UserId, TimeSpan.FromMinutes(10), "test", adminSession: null));
        await Pair.RunTicksSync(5); // their player data has to be loaded before they can leave
        await Server.RemoveDummySession(player);

        // A shell of its own: the pair's fails the test on any error the command writes.
        var shell = new KsRaidAdminCommandsTest.RecordingShell(Server.ResolveDependency<IConsoleHost>(), null);
        async Task Run(string command, params string[] args)
        {
            shell.Clear();
            await Server.WaitPost(() => shell.ConsoleHost.AvailableCommands[command].Execute(shell, string.Join(' ', args), args));
        }

        await Run("vcmutes");
        Assert.That(shell.Lines.Any(line => line.Text.Contains(player.Name)), "the mute is listed under the player's name");

        await Run("vcunmute", "KsVoiceNobodyOfThatName");
        Assert.That(shell.Lines.Single().Error, "the control: a name nobody has had is refused");

        await Run("vcunmute", byUserId ? player.UserId.ToString() : player.Name);
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(shell.Lines.Any(line => line.Error), Is.False, "the command accepts a player who has left");
            Assert.That(Server.System<KsVoiceSystem>().IsMuted(player.UserId), Is.False, "and lifts their mute");
        }));
    }

    /// <summary>
    ///     A name goes to whoever had it last, so one muted player's can lead to somebody else.
    /// </summary>
    [Test]
    public async Task AMutedPlayerWhoseNameWasTakenIsListedWithTheirUserId()
    {
        const string name = "KsVoiceReusedName";
        var voiceSystem = Server.System<KsVoiceSystem>();

        var muted = await Server.AddDummySession(name);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(voiceSystem.GetPlayerName(muted.UserId), Is.EqualTo(name), "the control: theirs alone"));
        await Server.RemoveDummySession(muted, removeUser: true); // or the same user would come back

        var other = await Server.AddDummySession(name);
        Assert.That(other.UserId, Is.Not.EqualTo(muted.UserId));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(voiceSystem.GetPlayerName(muted.UserId), Does.Contain(name).And.Contain(muted.UserId.ToString()));
            Assert.That(voiceSystem.GetPlayerName(other.UserId), Is.EqualTo(name));
        }));
        await Server.RemoveDummySession(other);
    }

    [Test]
    public async Task PlayerCommandsAreOpenToEveryone()
    {
        var adminManager = Server.ResolveDependency<IAdminManager>();
        var clientConGroupController = Client.ResolveDependency<IClientConGroupController>();

        // The pooled player is a host admin, who can run anything; take that away for the check.
        await Server.WaitPost(() => adminManager.DeAdmin(ServerSession!));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(clientConGroupController.CanCommand("vv"), Is.False,
                "control: de-adminning must actually take admin-only client commands away");

            foreach (var command in PlayerCommands)
            {
                Assert.That(clientConGroupController.CanCommand(command), Is.True,
                    $"{command} must be usable by every player");
            }
        });

        await Server.WaitPost(() => adminManager.ReAdmin(ServerSession!));
        await Pair.RunTicksSync(10);
    }
}
