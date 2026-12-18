using Content.IntegrationTests.Fixtures;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.PDA.Ringer;
using Content.Server.Roles;
using Content.Server.Station.Systems;
using Content.Shared.Antag;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaTraitorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    private static readonly EntProtoId TraitorRule = "KsAvariaTraitorRule";
    private static readonly ProtoId<AntagSpecifierPrototype> TraitorSpecifier = "KsAvariaTraitor";

    [Test]
    public async Task SelectedTraitorReceivesDedicatedUplink()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.System<StationSpawningSystem>().SpawnPlayerMob(map.GridCoords, new ProtoId<JobPrototype>("KsAvariaCrew"), null, null);
            var minds = SEntMan.System<SharedMindSystem>();
            var mind = minds.CreateMind(ServerSession!.UserId);
            minds.TransferTo(mind, user);
            SEntMan.System<RoleSystem>().MindAddRole(mind, "KsMindRoleAvariaTraitor");
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(TraitorRule);
            var selection = SEntMan.GetComponent<AntagSelectionComponent>(rule);
            var definition = SProtoMan.Index(TraitorSpecifier);
            var selected = new AfterAntagEntitySelectedEvent(ServerSession, user, (rule, selection), definition);
            SEntMan.EventBus.RaiseLocalEvent(rule, ref selected);
            Assert.That(mind.Comp.Objectives.Count, Is.EqualTo(1));
            var found = false;
            var stores = SEntMan.AllEntityQueryEnumerator<RingerAccessUplinkComponent, StoreComponent>();
            while (stores.MoveNext(out var uid, out _, out var store))
            {
                if (store.AccountOwner != mind.Owner)
                    continue;
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID, Is.EqualTo("KsAvariaTraitorUplink"));
                found = true;
            }
            Assert.That(found, Is.True);
            ticker.EndGameRule(rule);
        });
    }
}
