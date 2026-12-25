#nullable enable
using System.Linq;
using Content.Client._KS14.ChatLine;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestOf(typeof(KsFloodSuccessionSystem))]
public sealed class KsFloodSuccessionTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private readonly EntProtoId _constructorPrototype = "KsFloodConstructor";
    private readonly EntProtoId _overseerPrototype = "KsFloodOverseer";
    private readonly EntProtoId _scoutPrototype = "KsFloodScout";

    private int Lines => CEntMan.System<KsChatLineSystem>().LinesReceived;

    private static Entity<ActionComponent>? Claim(IEntityManager entityManager, EntityUid uid)
    {
        var actions = entityManager.System<SharedActionsSystem>();
        foreach (var action in actions.GetActions(uid))
        {
            if (actions.GetEvent(action.Owner) is KsFloodEvolveActionEvent { NeedsLeadership: true })
                return action;
        }

        return null;
    }

    private async Task AssertOffered(bool offered, string why)
    {
        await RunSeconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(Claim(SEntMan, SPlayer) != null, Is.EqualTo(offered), why));
        await Client.WaitAssertion(() => Assert.That(Claim(CEntMan, CPlayer) != null, Is.EqualTo(offered), why));
    }

    [Test]
    public async Task OfferedOnlyWhileTheHiveCanTakeAnOverseer()
    {
        await AssertOffered(true, "A hive without an overseer may be led.");
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(1)));

        EntityUid scoutUid = default;
        await Server.WaitPost(() => scoutUid = SEntMan.SpawnAtPosition(_scoutPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await AssertOffered(false, "A scout is about to lead.");
        await Server.WaitPost(() => SEntMan.DeleteEntity(scoutUid));
        await AssertOffered(true, "The scout is gone.");
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(2)));

        EntityUid overseerUid = default;
        await Server.WaitPost(() => overseerUid = SEntMan.SpawnAtPosition(_overseerPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await AssertOffered(false, "An overseer lives.");

        var recovery = TimeSpan.FromSeconds(5);
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // The real recovery takes minutes.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.RecoveryTime = recovery;
#pragma warning restore RA0002
            SEntMan.DeleteEntity(overseerUid);
        });
        await AssertOffered(false, "The hive is recovering.");
        await RunSeconds((float)recovery.TotalSeconds);
        await AssertOffered(true, "The hive has recovered.");
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(4), "The overseer's death is told in a line of its own."));
    }

    [Test]
    public async Task EachPlayerIsToldOncePerOffer()
    {
        await AssertOffered(true, "A hive without an overseer may be led.");
        EntityUid otherUid = default;
        await Server.WaitPost(() => otherUid = SEntMan.SpawnAtPosition(_constructorPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await RunTicks(10);

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, otherUid));
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(2), "Taking another constructor tells its player."));

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, SPlayer));
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(2), "Coming back does not repeat it."));
    }

    [Test]
    public async Task ASecondPlayerInTheSameBodyIsTold()
    {
        await AssertOffered(true, "A hive without an overseer may be led.");
        EntityUid otherUid = default;
        await Server.WaitPost(() => otherUid = SEntMan.SpawnAtPosition(_constructorPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        var dummy = (await Server.AddDummySessions(1)).Single();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(dummy, otherUid));
        await RunTicks(10);
        await Server.RemoveDummySession(dummy);
        await RunTicks(10);

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, otherUid));
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(Lines, Is.EqualTo(2), "The body's next player was not told."));
    }

    [Test]
    public async Task TwoClaimsInOneTickMakeOneOverseer()
    {
        await AssertOffered(true, "A hive without an overseer may be led.");
        EntityUid otherUid = default;
        await Server.WaitPost(() => otherUid = SEntMan.SpawnAtPosition(_constructorPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await RunTicks(10);

        await Server.WaitPost(() =>
        {
            var actions = SEntMan.System<SharedActionsSystem>();
            var claims = new[] { (SPlayer, Claim(SEntMan, SPlayer)!.Value), (otherUid, Claim(SEntMan, otherUid)!.Value) };
            foreach (var (uid, action) in claims)
                actions.PerformAction(uid, action, predicted: false);
        });
        await RunTicks(10);

        await Server.WaitAssertion(() =>
        {
            var count = 0;
            var query = SEntMan.EntityQueryEnumerator<KsFloodOverseerComponent>();
            while (query.MoveNext(out _, out _))
                count++;
            Assert.That(count, Is.EqualTo(1));
        });
    }
}
