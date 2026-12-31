#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Forms;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Mind;
using Robust.Server.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The AI plays a player's form while they are disconnected, and gives it back.
/// </summary>
/// <remarks>A real round (no dummy ticker), as reconnecting writes the player to it.</remarks>
[TestFixture]
[TestOf(typeof(KsFloodFormSystem))]
public sealed class KsFloodDisconnectedPlayerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { DummyTicker = false, Connected = true, Dirty = true };

    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Ghost = "MobObserver";
    private static readonly EntProtoId OtherBody = "MobHuman";

    /// <summary>What the player is in while the form waits for them.</summary>
    public enum Visiting
    {
        Nothing,

        /// <summary>A ghost that may return, which goes when they disconnect.</summary>
        Ghost,

        /// <summary>Something that is still there when they are back, for them to be put in rather than the form.</summary>
        OtherBody,
    }

    [Test]
    public async Task TheAiPlaysTheFormOfADisconnectedPlayerUntilTheyAreBack([Values] Visiting visiting)
    {
        var map = await Pair.CreateTestMap();
        var formUid = EntityUid.Invalid;
        var name = string.Empty;
        await Server.WaitPost(() =>
        {
            formUid = SEntMan.SpawnEntity(Combat, map.GridCoords);
            name = ServerSession!.Name;
            var mindSystem = SEntMan.System<SharedMindSystem>();
            var mind = mindSystem.CreateMind(ServerSession.UserId); // takes over from the mind the round gave them
            mindSystem.TransferTo(mind, formUid, mind: mind.Comp);
            if (visiting != Visiting.Nothing)
                mindSystem.Visit(mind, SEntMan.SpawnEntity(visiting == Visiting.Ghost ? Ghost : OtherBody, map.GridCoords), mind.Comp);
        });
        await Pair.RunTicksSync(5);
        await AssertPlayedByAi(formUid, false, "while its player is connected");

        var clientNetManager = Client.ResolveDependency<IClientNetManager>();
        await Client.WaitPost(() => clientNetManager.ClientDisconnect("For testing"));
        await Pair.RunTicksSync(20);
        Assert.That(Server.ResolveDependency<IPlayerManager>().PlayerCount, Is.Zero, "precondition: the player is gone");
        await AssertPlayedByAi(formUid, true, "once its player disconnected");

        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => clientNetManager.ClientConnect(null!, 0, name));
        await Pair.RunTicksSync(20);
        Assert.That(Server.ResolveDependency<IPlayerManager>().PlayerCount, Is.EqualTo(1), "precondition: the player is back");
        await AssertPlayedByAi(formUid, false, "once its player is back");
    }

    private async Task AssertPlayedByAi(EntityUid formUid, bool expected, string when)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(formUid), "precondition: the form is alive");
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.System<KsFloodFormSystem>().IsAutonomous(formUid), Is.EqualTo(expected), $"counted as the AI's {when}");
                Assert.That(SEntMan.System<NPCSystem>().IsAwake(formUid, SEntMan.GetComponent<HTNComponent>(formUid)), Is.EqualTo(expected), $"its NPC brain awake {when}");
            });
        });
    }
}
