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
///     A cargo lift on a raid with the district power grid: a bus load, so it follows its own district's relay.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string LiftPrototypes = @"
- type: entity
  id: KsTestRaidGridLift
  components:
  - type: Transform
    anchored: true
  - type: ApcPowerReceiver
  - type: KsPowerBusLoad
  - type: KsExtractionLift
";

    private readonly EntProtoId _gridLift = "KsTestRaidGridLift";

    private EntityUid SpawnLiftIn(EntityUid raidMapUid, int district)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var tile = gridComponent.DistrictOfTile.Where(pair => pair.Value == district).Select(pair => pair.Key).OrderBy(tile => tile.X).ThenBy(tile => tile.Y).First();
        var coordinates = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
        return SEntMan.SpawnAtPosition(_gridLift, coordinates);
    }

    private bool LiftRefuses(EntityUid liftUid)
    {
        return !SEntMan.System<KsExtractionPointSystem>().CanExtract(liftUid, liftUid, out _);
    }

    [Test]
    public async Task ALiftFollowsItsOwnDistrictsPower()
    {
        var raidMapUid = await MakeRaid(1);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        EntityUid sectorLift = default, coreLift = default;
        await Server.WaitPost(() =>
        {
            sectorLift = SpawnLiftIn(raidMapUid, strip.District);
            coreLift = SpawnLiftIn(raidMapUid, KsRaidDistricts.Core);
        });

        await WaitUntil(() => AllPowered([sectorLift, coreLift]));
        await Server.WaitAssertion(() =>
        {
            Assert.That(LiftRefuses(sectorLift), Is.False, "a lift in a powered sector should take people");
            Assert.That(LiftRefuses(coreLift), Is.False, "a lift in the powered core should take people");
        });

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => NonePowered([sectorLift]));
        await Server.WaitAssertion(() =>
        {
            Assert.That(LiftRefuses(sectorLift), Is.True, "a lift in a sector whose relay is open should refuse");
            Assert.That(LiftRefuses(coreLift), Is.False, "the core's lift should not follow a sector's relay");
        });

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, true));
        await WaitUntil(() => AllPowered([sectorLift]));
        await Server.WaitAssertion(() => Assert.That(LiftRefuses(sectorLift), Is.False, "the lift should take people again once its relay is closed"));
    }
}
