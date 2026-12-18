#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared._KS14.Flood;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestOf(typeof(SharedKsFloodSystem))]
public sealed class KsFloodPredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private static NetEntity[] Floors(IEntityManager entities)
    {
        var floors = new List<NetEntity>();
        var query = entities.AllEntityQueryEnumerator<KsBiomassComponent>();
        while (query.MoveNext(out var uid, out var biomass))
        {
            if (biomass.Floor && !entities.IsQueuedForDeletion(uid))
                floors.Add(entities.GetNetEntity(uid));
        }

        return floors.ToArray();
    }

    [Test]
    public async Task RepeatedFloorInputReconcilesToOneServerFloor()
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => config.SetCVar(CVars.NetPredictTickBias, 4));
        await RunTicks(5);

        NetEntity action = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Floors(SEntMan), Is.Empty);
            var actions = SEntMan.System<SharedActionsSystem>();
            var floor = actions.GetActions(SPlayer).Single(a =>
                actions.GetEvent(a.Owner) is KsFloodActionEvent { Ability: FloodAbility.Floor });
            action = SEntMan.GetNetEntity(floor.Owner);
        });

        await Client.WaitPost(() =>
        {
            CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(action));
            CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(action));
        });

        var predicted = false;
        for (var i = 0; i < 15; i++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                var floors = Floors(CEntMan);
                Assert.That(floors.Length, Is.LessThanOrEqualTo(1));
                if (floors.Length == 1 && floors[0].IsClientSide())
                {
                    var component = CEntMan.GetComponent<ActionComponent>(CEntMan.GetEntity(action));
                    Assert.That(CEntMan.System<SharedActionsSystem>().IsCooldownActive(component), Is.True);
                    predicted = true;
                }
            });
        }

        Assert.That(predicted, Is.True, "Expected a local floor before server reconciliation.");
        NetEntity authoritative = default;
        await Server.WaitAssertion(() => authoritative = Floors(SEntMan).Single());
        await Client.WaitAssertion(() => Assert.That(Floors(CEntMan).Single(), Is.EqualTo(authoritative)));
    }
}
