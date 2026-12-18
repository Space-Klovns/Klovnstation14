using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Avaria;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaRelayTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;
    private readonly EntProtoId _network = "KsAvariaTestRelayNetwork";
    private static readonly EntProtoId Crowbar = "Crowbar";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaTestRelayNetwork
  components:
  - type: KsAvariaRelayNetwork
    requiredItems: 2
    additionalItemsPerLostRelay: 2
    itemPool: [Crowbar]
- type: entity
  id: KsAvariaTestRelay
  components:
  - type: KsAvariaRelay
";

    [Test]
    public async Task SharedProgressRequiresMoreAfterRelayLoss()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsAvariaRelaySystem>();
            var network = SEntMan.SpawnEntity(_network, map.GridCoords);
            var first = SEntMan.SpawnEntity("KsAvariaTestRelay", map.GridCoords);
            var second = SEntMan.SpawnEntity("KsAvariaTestRelay", map.GridCoords);
            var state = SEntMan.GetComponent<KsAvariaRelayNetworkComponent>(network);
            Assert.That(system.StartNetwork((network, state), new[] { first, second }), Is.True);
            Assert.That(system.StartNetwork((network, state), new[] { first, second }), Is.False);
            var wrong = SEntMan.SpawnEntity("Screwdriver", map.GridCoords);
            Assert.That(system.Submit(first, wrong), Is.False);
            var item = SEntMan.SpawnEntity("Crowbar", map.GridCoords);
            Assert.That(system.Submit(first, item), Is.True);
            Assert.That(system.Submit(second, item), Is.False, "the same item cannot be submitted twice while queued for deletion");
            Assert.That(state.Delivered, Is.EqualTo(1));
            SEntMan.DeleteEntity(first);
            Assert.That(state.Lost, Is.EqualTo(1));
            for (var i = 0; i < 2; i++)
                Assert.That(system.Submit(second, SEntMan.SpawnEntity("Crowbar", map.GridCoords)), Is.True);
            Assert.That(state.Complete, Is.False);
            Assert.That(system.Submit(second, SEntMan.SpawnEntity("Crowbar", map.GridCoords)), Is.True);
            Assert.That(state.Complete, Is.True);
            Assert.That(state.Active, Is.False);
            SEntMan.DeleteEntity(network);
            Assert.That(SEntMan.GetComponent<KsAvariaRelayComponent>(second).Network, Is.Null);
        });
    }

    [Test]
    public async Task LosingLastRelayFailsObjective()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var network = SEntMan.SpawnEntity(_network, map.GridCoords);
            var relay = SEntMan.SpawnEntity("KsAvariaTestRelay", map.GridCoords);
            var state = SEntMan.GetComponent<KsAvariaRelayNetworkComponent>(network);
            Assert.That(SEntMan.System<KsAvariaRelaySystem>().StartNetwork((network, state), new[] { relay }), Is.True);
            SEntMan.DeleteEntity(relay);
            Assert.That(state.Failed, Is.True);
            Assert.That(state.Active, Is.False);
        });
    }

    [Test]
    public async Task ExamineUsesRequestedItemNameInExaminerLanguage()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var network = SEntMan.SpawnEntity(_network, map.GridCoords);
            var relay = SEntMan.SpawnEntity("KsAvariaTestRelay", map.GridCoords);
            var state = SEntMan.GetComponent<KsAvariaRelayNetworkComponent>(network);
            Assert.That(SEntMan.System<KsAvariaRelaySystem>().StartNetwork((network, state), new[] { relay }), Is.True);
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            var prototype = SProtoMan.Index(Crowbar);
            var names = new List<string>();
            foreach (var culture in new[] { "en-US", "ru-RU" })
            {
                using (localization.BeginCultureScope(culture))
                {
                    var name = localization.GetLocalizedPrototypeName(prototype);
                    var examine = new ExaminedEvent(new FormattedMessage(), relay, relay, true, false);
                    SEntMan.EventBus.RaiseLocalEvent(relay, examine);
                    Assert.That(examine.GetTotalMessage().ToMarkup(), Does.Contain(name));
                    names.Add(name);
                }
            }
            Assert.That(names[0], Is.Not.EqualTo(names[1]));
        });
    }
}
