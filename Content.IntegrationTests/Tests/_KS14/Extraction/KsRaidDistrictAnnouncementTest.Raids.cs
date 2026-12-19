#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

public sealed partial class KsRaidDistrictAnnouncementTest
{
    /// <summary>
    ///     What a raid ended with, plant down, is not the next raid's: its first district coming back is announced.
    /// </summary>
    [Test]
    public async Task APlantLeftDownAtRaidEndDoesNotSwallowTheNextRaidsAnnouncements()
    {
        var (firstMapUid, _) = await EnterRaid();
        var ruleUid = SComp<KsRaidMapComponent>(firstMapUid).RuleUid;
        var generator = SComp<KsRaidPowerComponent>(firstMapUid).Generator!.Value;
        var sectorStrips = SComp<KsRaidPowerGridComponent>(firstMapUid).Strips.Values.Where(strip => strip.District >= 0).ToList();

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generator, false));
        await WaitUntil(() => sectorStrips.All(strip => !IsLive(firstMapUid, strip)));
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await WaitUntil(() => SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid is { } mapUid && mapUid != firstMapUid);

        var (secondMapUid, strip) = await EnterActiveRaid(ruleUid);
        Assert.That(secondMapUid, Is.Not.EqualTo(firstMapUid), "precondition: a second raid");

        await SwitchRelay(secondMapUid, strip, on: false);
        await SwitchRelay(secondMapUid, strip, on: true);
        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { DistrictLost, DistrictRestored }), "the new raid's district is announced both ways"));
    }
}
