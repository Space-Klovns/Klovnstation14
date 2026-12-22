using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.StationEvents.Components;
using Content.Shared._KS14.EntityTable;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.Conditions;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.GameTicking.Rules;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
public sealed class KsFloodOutbreakSchedulerTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Flood = "KsFloodOutbreak";
    private static readonly EntProtoId Dynamic = "DynamicRule";
    private static readonly ProtoId<EntityTablePrototype> BasicEvents = "ModerateAntagEventsTable";

    [Test]
    public async Task FloodIsARareHighThreatMidroundEvent()
    {
        await Server.WaitAssertion(() =>
        {
            var proto = SProtoMan.Index(Flood);
            Assert.That(proto.TryComp<StationEventComponent>(out var stationEvent, SEntMan.ComponentFactory), Is.True);
            Assert.That(proto.TryComp<DynamicRuleCostComponent>(out var cost, SEntMan.ComponentFactory), Is.True);
            Assert.That(stationEvent!.Weight, Is.EqualTo(1));
            Assert.That(stationEvent.EarliestStart, Is.EqualTo(45));
            Assert.That(stationEvent.MinimumPlayers, Is.EqualTo(40));
            Assert.That(stationEvent.MaxOccurrences, Is.EqualTo(1));
            Assert.That(stationEvent.OccursDuringRoundEnd, Is.False);
            Assert.That(cost!.Cost, Is.EqualTo(200));
            Assert.That(SEntMan.System<EntityTableSystem>().GetSpawns(SProtoMan.Index(BasicEvents)), Does.Contain(Flood));
        });
    }

    [TestCase(40, 45, 200f, false, true)]
    [TestCase(39, 45, 200f, false, false)]
    [TestCase(40, 44, 200f, false, false)]
    [TestCase(40, 45, 199f, false, false)]
    [TestCase(40, 45, 200f, true, false)]
    public async Task DynamicHonoursOutbreakRestrictions(int players, int minutes, float budget, bool alreadyRan, bool eligible)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SProtoMan.Index(Dynamic).TryComp<DynamicRuleComponent>(out var dynamicRule, SEntMan.ComponentFactory), Is.True);
            var all = (AllSelector) dynamicRule!.Table;
            var selector = all.Children.OfType<GroupSelector>()
                .SelectMany(group => group.Children.OfType<EntSelector>())
                .Single(child => child.Id == Flood);
            Assert.That(selector.Weight, Is.EqualTo(1));

            IReadOnlyList<(TimeSpan, string)> previous = alreadyRan
                ? new[] { (TimeSpan.FromMinutes(45), Flood.Id) }
                : Array.Empty<(TimeSpan, string)>();
            var context = new EntityTableContext(new Dictionary<string, object>
            {
                [KsSimulationContextKeys.PlayerCount] = players,
                [KsSimulationContextKeys.RoundDuration] = TimeSpan.FromMinutes(minutes),
                [KsSimulationContextKeys.PreviousGameRules] = previous,
                [HasBudgetCondition.BudgetContextKey] = budget,
            });
            Assert.That(selector.CheckConditions(SEntMan, SProtoMan, context), Is.EqualTo(eligible));
        });
    }
}
