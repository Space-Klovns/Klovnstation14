#nullable enable
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Rule;
using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

public sealed partial class KsRaidReinforcementTest
{
    [Test]
    public async Task NothingArrivesNearThePurge()
    {
        var (ruleUid, mapUid) = await StartRaid();
        var settings = Settings;
        var before = 0;
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), settings.StopBeforeEnd / 2), Is.True);
            Kill(LiveNpcsOn(mapUid));
            before = LiveNpcsOn(mapUid).Count;
        });

        await RunSeconds(settings.Interval.TotalSeconds * 3);

        await Server.WaitAssertion(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            Assert.That(Standing(state), Is.LessThan(Planned(state)), "precondition: the groups are below their plans");
            Assert.That(LiveNpcsOn(mapUid), Has.Count.EqualTo(before), "somebody arrived inside the stop time");
        });

        // The end moves back out, as when an override is lifted: the same groups are topped up again.
        await Server.WaitPost(() => Assert.That(
            Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), settings.StopBeforeEnd * 3), Is.True));

        var resumed = false;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float)(settings.Interval.TotalSeconds * 4));
        for (var tick = 0; tick < capTicks && !resumed; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => resumed = LiveNpcsOn(mapUid).Count > before);
        }

        Assert.That(resumed, Is.True, "nobody arrived once the raid's end had moved back out of the stop time");
    }
}
