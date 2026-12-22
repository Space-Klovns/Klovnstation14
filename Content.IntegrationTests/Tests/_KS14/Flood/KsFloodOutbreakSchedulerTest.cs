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
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Flood = "KsFloodOutbreak";
    private static readonly EntProtoId Dynamic = "DynamicRule";
    private static readonly ProtoId<EntityTablePrototype> BasicEvents = "ModerateAntagEventsTable";

    [Test]
    public async Task OutbreakIsAMidroundAntagEvent()
    {
        await Server.WaitAssertion(() =>
        {
            var proto = SProtoMan.Index(Flood);
            Assert.That(proto.TryComp<StationEventComponent>(out _, SEntMan.ComponentFactory), Is.True);
            Assert.That(proto.TryComp<DynamicRuleCostComponent>(out _, SEntMan.ComponentFactory), Is.True);
            Assert.That(SEntMan.System<EntityTableSystem>().GetSpawns(SProtoMan.Index(BasicEvents)), Does.Contain(Flood));
        });
    }

    // Each case falls short of the StationEvent's own limits by the given amounts, so the copy of those
    // limits in the dynamic rule's conditions cannot drift from it.
    [TestCase(0, 0, 0, false, true)]
    [TestCase(1, 0, 0, false, false)]
    [TestCase(0, 1, 0, false, false)]
    [TestCase(0, 0, 1, false, false)]
    [TestCase(0, 0, 0, true, false)]
    public async Task DynamicHonoursOutbreakRestrictions(
        int playersShort,
        int minutesShort,
        int budgetShort,
        bool usedUp,
        bool eligible)
    {
        await Server.WaitAssertion(() =>
        {
            var proto = SProtoMan.Index(Flood);
            Assert.That(proto.TryComp<StationEventComponent>(out var stationEvent, SEntMan.ComponentFactory), Is.True);
            Assert.That(proto.TryComp<DynamicRuleCostComponent>(out var cost, SEntMan.ComponentFactory), Is.True);
            Assert.That(SProtoMan.Index(Dynamic).TryComp<DynamicRuleComponent>(out var dynamicRule, SEntMan.ComponentFactory), Is.True);
            var all = (AllSelector) dynamicRule!.Table;
            var selector = all.Children.OfType<GroupSelector>()
                .SelectMany(group => group.Children.OfType<EntSelector>())
                .Single(child => child.Id == Flood);

            var minutes = stationEvent!.EarliestStart - minutesShort;
            var previous = Enumerable
                .Repeat((TimeSpan.FromMinutes(minutes), Flood.Id), usedUp ? stationEvent.MaxOccurrences!.Value : 0)
                .ToList();
            var context = new EntityTableContext(new Dictionary<string, object>
            {
                [KsSimulationContextKeys.PlayerCount] = stationEvent.MinimumPlayers - playersShort,
                [KsSimulationContextKeys.RoundDuration] = TimeSpan.FromMinutes(minutes),
                [KsSimulationContextKeys.PreviousGameRules] = (IReadOnlyList<(TimeSpan, string)>) previous,
                [HasBudgetCondition.BudgetContextKey] = (float)cost!.Cost - budgetShort,
            });
            Assert.That(selector.CheckConditions(SEntMan, SProtoMan, context), Is.EqualTo(eligible));
        });
    }
}
