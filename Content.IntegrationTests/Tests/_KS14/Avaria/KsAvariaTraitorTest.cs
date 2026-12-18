using Content.IntegrationTests.Fixtures;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.PDA.Ringer;
using Content.Server.Roles;
using Content.Server.Station.Systems;
using Content.Shared.Antag;
using Content.Shared._KS14.CCVar;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Configuration;
using ClientBriefingSystem = Content.Client._KS14.Avaria.KsAvariaTraitorBriefingSystem;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaTraitorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    private static readonly EntProtoId TraitorRule = "KsAvariaTraitorRule";
    private static readonly ProtoId<AntagSpecifierPrototype> TraitorSpecifier = "KsAvariaTraitor";

    [TestCase("en-US")]
    [TestCase("ru-RU")]
    public async Task SelectedTraitorReceivesDedicatedUplink(string culture)
    {
        var map = await Pair.CreateTestMap();
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, culture));
        var oldCount = CEntMan.System<ClientBriefingSystem>().ReceivedCount;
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
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var briefing = CEntMan.System<ClientBriefingSystem>();
            Assert.That(briefing.ReceivedCount, Is.EqualTo(oldCount + 1));
            Assert.That(briefing.LastMessage, Does.Contain(culture == "ru-RU" ? "вражеский агент" : "hostile agent"));
        });
    }
}
