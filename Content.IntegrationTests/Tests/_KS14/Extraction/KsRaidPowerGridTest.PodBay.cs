#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Power;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A escape pod bay on a raid with the district power grid: a bus load, so it follows its own district's relay.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string PodBayPrototypes = @"
- type: entity
  id: KsTestRaidGridPodBay
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
  - type: KsPowerBusLoad
  - type: KsEscapePodBay
";

    private readonly EntProtoId _gridPodBay = "KsTestRaidGridPodBay";

    private EntityUid SpawnPodBayIn(EntityUid raidMapUid, int district)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var tile = gridComponent.DistrictOfTile.Where(pair => pair.Value == district).Select(pair => pair.Key).OrderBy(tile => tile.X).ThenBy(tile => tile.Y).First();
        var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
        return SEntMan.SpawnAtPosition(_gridPodBay, coordinates);
    }

    private bool PodBayRefuses(EntityUid podBayUid)
    {
        return !SEntMan.System<KsExtractionPointSystem>().CanExtract(podBayUid, podBayUid, out _);
    }

    [Test]
    public async Task APodBayFollowsItsOwnDistrictsPower()
    {
        var raidMapUid = await MakeRaid(1);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        EntityUid sectorPodBay = default, corePodBay = default;
        await Server.WaitPost(() =>
        {
            sectorPodBay = SpawnPodBayIn(raidMapUid, strip.District);
            corePodBay = SpawnPodBayIn(raidMapUid, KsRaidDistricts.Core);
        });

        await WaitUntil(() => AllPowered([sectorPodBay, corePodBay]));
        await Server.WaitAssertion(() =>
        {
            Assert.That(PodBayRefuses(sectorPodBay), Is.False, "a bay in a powered sector should take people");
            Assert.That(PodBayRefuses(corePodBay), Is.False, "a bay in the powered core should take people");
        });

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => NonePowered([sectorPodBay]));
        await Server.WaitAssertion(() =>
        {
            Assert.That(PodBayRefuses(sectorPodBay), Is.True, "a bay in a sector whose relay is open should refuse");
            Assert.That(PodBayRefuses(corePodBay), Is.False, "the core's bay should not follow a sector's relay");
        });

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, true));
        await WaitUntil(() => AllPowered([sectorPodBay]));
        await Server.WaitAssertion(() => Assert.That(PodBayRefuses(sectorPodBay), Is.False, "the bay should take people again once its relay is closed"));
    }
}
