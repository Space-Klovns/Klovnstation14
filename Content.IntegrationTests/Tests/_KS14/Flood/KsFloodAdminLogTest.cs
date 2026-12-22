using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Flood.Hive;
using Content.Server.Administration.Logs;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared.Administration.Logs;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsSharedFloodHiveStatusSystem))]
public sealed class KsFloodAdminLogTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new()
    {
        AdminLogsEnabled = true,
        DummyTicker = false,
        Connected = true,
        Dirty = true,
    };

    private static readonly EntProtoId Overseer = "KsFloodOverseer";

    [SidedDependency(Side.Server)] private readonly IAdminLogManager _sAdminLogManager = null!;

    [Test]
    public async Task DirectivesAreAdminLogged()
    {
        var map = await Pair.CreateTestMap();
        var directive = $"meet at the chapel {Guid.NewGuid():N}";
        await Server.WaitAssertion(() =>
        {
            var overseer = SSpawnAtPosition(Overseer, map.GridCoords);
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(overseer, KsFloodUiKey.Hive, overseer), Is.True);

            SEntMan.EventBus.RaiseLocalEvent(overseer,
                (object)new KsFloodDirectiveMessage(directive) { Actor = overseer, UiKey = KsFloodUiKey.Hive },
                true);
        });

        var logged = false;
        for (var attempt = 0; attempt < 60 && !logged; attempt++)
        {
            await Server.WaitRunTicks(10);
            var logs = await _sAdminLogManager.CurrentRoundLogs(new LogFilter { Search = directive });
            logged = logs.Count > 0;
        }

        Assert.That(logged, Is.True, "An overseer's directive is player-written text and should be admin logged.");
    }
}
