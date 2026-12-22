#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Chat;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Chat;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>What a fighter says in their deathmatch clone stays out of the admin log; the round's own chat does not.</summary>
[TestFixture]
[TestOf(typeof(KsNoChatLogsComponent))]
public sealed class KsDeathmatchChatLogTest : KsDeathmatchTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false, AdminLogsEnabled = true };

    private readonly EntProtoId _human = "MobHuman";

    [Test]
    public async Task AFighterInTheirCloneLeavesNoChatLogs()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        await StartMatch(fighters.Take(2).ToList());
        var clone = CloneOf(fighters[0]);

        var inClone = $"deathmatch chat {System.Guid.NewGuid()}";
        var inRound = $"round chat {System.Guid.NewGuid()}";
        await Server.WaitPost(() =>
        {
            var chat = SEntMan.System<ChatSystem>();
            chat.TrySendInGameICMessage(clone, inClone, InGameICChatType.Speak, false);
            chat.TrySendInGameICMessage(clone, inClone, InGameICChatType.Whisper, false);
            chat.TrySendInGameICMessage(clone, inClone, InGameICChatType.Emote, false);

            // Someone in the round, who is logged as ever.
            var mob = SEntMan.SpawnAtPosition(_human, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(fighters[2].Session, mob);
            chat.TrySendInGameICMessage(mob, inRound, InGameICChatType.Speak, false);
        });

        // The round's line is written after the clone's would have been, so once it is in, the clone's would be too.
        var adminLogs = Server.ResolveDependency<IAdminLogManager>();
        await PoolManager.WaitUntil(Server, async () =>
            (await adminLogs.CurrentRoundLogs(new LogFilter { Search = inRound })).Count > 0);

        var cloneLogs = await adminLogs.CurrentRoundLogs(new LogFilter { Search = inClone });
        Assert.That(cloneLogs.Select(log => log.Message), Is.Empty, "what the clone said was logged");
    }
}
