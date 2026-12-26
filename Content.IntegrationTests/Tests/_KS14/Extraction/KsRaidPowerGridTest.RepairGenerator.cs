#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.NPC.Repair;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Power;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Repair crews and the plant's generator, which every district hangs on: switched off, it is one crew member's first
///         act, before any strip's; gone, there is nothing to repair; switched on by anyone, the strips still wrong are
///         dispatched.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    private EntityUid Generator(EntityUid raidMapUid)
    {
        return SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value;
    }

    private bool AllDistrictsLive(EntityUid raidMapUid, bool live = true)
    {
        return SComp<KsRaidPowerGridComponent>(raidMapUid).Strips.Values.All(strip => IsDistrictLive(raidMapUid, strip) == live);
    }

    /// <summary>
    ///     The free floor tile of the core strip's room (the plant's) nearest to the generator.
    /// </summary>
    private Vector2i TileByGenerator(EntityUid raidMapUid)
    {
        var coreStrip = SComp<KsRaidPowerGridComponent>(raidMapUid).Strips[KsRaidDistricts.Core];
        var generatorTile = SComp<KsRaidPowerComponent>(raidMapUid).PlantTiles[0];
        return FreeTilesNear(raidMapUid, coreStrip).OrderBy(tile => (tile - generatorTile).LengthSquared).First();
    }

    [Test]
    public async Task AGeneratorSwitchedOffIsSwitchedOnByTheOneCrewMemberNearestToIt()
    {
        var raidMapUid = await MakeRaid(1);
        var sectorStrip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var generatorUid = Generator(raidMapUid);

        EntityUid byGenerator = default, bySector = default;
        await Server.WaitPost(() =>
        {
            byGenerator = SpawnCrew(raidMapUid, TileByGenerator(raidMapUid));
            bySector = SpawnCrew(raidMapUid, FreeTilesNear(raidMapUid, sectorStrip)[0]);
            Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));

        var nearWent = false;
        var otherWent = false;
        await WaitUntilRepaired(() =>
        {
            nearWent |= JobDistrict(byGenerator) != null;
            otherWent |= JobDistrict(bySector) != null;
            return AllDistrictsLive(raidMapUid);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "the generator should be switched back on");
            Assert.That(AllDistrictsLive(raidMapUid), Is.True, "every district should be live again");
            Assert.That(nearWent, Is.True, "the one nearest the generator should be sent");
            Assert.That(otherWent, Is.False, "one crew member for the generator, not one for each dark district");
        });
    }

    [Test]
    public async Task TheGeneratorIsSwitchedOnBeforeARelayThatIsOff([Values] bool core)
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var strip = core ? gridComponent.Strips[KsRaidDistricts.Core] : FirstSectorStrip(gridComponent);
        var generatorUid = Generator(raidMapUid);

        await Server.WaitPost(() => SpawnCrew(raidMapUid, TileByGenerator(raidMapUid)));
        await Server.WaitPost(() =>
        {
            var switchSystem = Server.System<KsPowerSwitchSystem>();
            switchSystem.SetOn(strip.Relay, false);
            switchSystem.SetOn(generatorUid, false);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));

        var relayClosedFirst = false;
        await WaitUntilRepaired(() =>
        {
            relayClosedFirst |= SComp<KsPowerSwitchComponent>(strip.Relay).On && !SComp<KsPowerSwitchComponent>(generatorUid).On;
            return AllDistrictsLive(raidMapUid);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(relayClosedFirst, Is.False, "nobody closes a relay with nothing feeding it");
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "the generator should be switched back on");
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "the relay should be closed after it");
            Assert.That(AllDistrictsLive(raidMapUid), Is.True);
        });
    }

    /// <summary>
    ///     Throwing a relay and throwing the generator are the same kind of act: one begun on the relay must not end on a
    ///         generator that is across the map.
    /// </summary>
    [Test]
    public async Task AnActBegunOnARelayDoesNotSwitchTheGeneratorFromThere()
    {
        var (near, _, strip, raidMapUid) = await SetUpCrewAtSector(1);
        var generatorUid = Generator(raidMapUid);
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));

        var began = false;
        await WaitUntilRepaired(() =>
        {
            if (SComp<KsNpcRepairCrewComponent>(near).StepState != KsRepairStepState.Running)
                return false;

            began = true;
            Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false);
            return true;
        });
        Assert.That(began, Is.True, "precondition: the nearer one begins on the relay");

        await WaitUntilRepaired(() => SComp<KsNpcRepairCrewComponent>(near).StepState != KsRepairStepState.Running);
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.False, "it is nowhere near the generator"));
    }

    [Test]
    public async Task WithTheGeneratorDestroyedNobodyClosesARelay()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);

        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(Generator(raidMapUid));
            Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));
        await Pair.RunSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.False, "there is nothing to feed it");
            Assert.That(JobDistrict(near), Is.Null);
            Assert.That(JobDistrict(far), Is.Null);
        });
    }

    [Test]
    public async Task AGeneratorSwitchedOnByHandSendsTheCrewToARelayStillOff()
    {
        var raidMapUid = await MakeRaid(1);
        var strip = FirstSectorStrip(SComp<KsRaidPowerGridComponent>(raidMapUid));
        var generatorUid = Generator(raidMapUid);

        // Nobody to send while it all goes dark: the crew member arrives after.
        await Server.WaitPost(() =>
        {
            var switchSystem = Server.System<KsPowerSwitchSystem>();
            switchSystem.SetOn(strip.Relay, false);
            switchSystem.SetOn(generatorUid, false);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));
        var crewUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            crewUid = SpawnCrew(raidMapUid, FreeTilesNear(raidMapUid, strip)[0]);
            Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, true);
        });

        await Server.WaitAssertion(() => Assert.That(HasJob(crewUid, strip), Is.True, "the relay still off is someone's job now"));
        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() => Assert.That(IsDistrictLive(raidMapUid, strip), Is.True));
    }

    [Test]
    public async Task AJobForTheGeneratorAloneEndsWhenSomeoneElseSwitchesItOn()
    {
        var (near, far, _, raidMapUid) = await SetUpCrewAtSector(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var generatorUid = Generator(raidMapUid);

        // No strip has anything the crew can put right, so the generator is all there is to do.
        await Server.WaitPost(() =>
        {
            Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false);
            foreach (var strip in gridComponent.Strips.Values)
                SEntMan.DeleteEntity(strip.Relay);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));
        await Server.WaitAssertion(() =>
            Assert.That(JobDistrict(near) ?? JobDistrict(far), Is.Not.Null, "precondition: one is sent for the generator"));

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, true));
        await Server.WaitAssertion(() =>
        {
            Assert.That(JobDistrict(near), Is.Null, "nothing left for it to do");
            Assert.That(JobDistrict(far), Is.Null);
        });
    }

    [Test]
    public async Task OneCrewMemberPutsRightEveryStripLeftOff()
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        KsRaidStrip[] strips = [gridComponent.Strips[KsRaidDistricts.Core], FirstSectorStrip(gridComponent)];

        await Server.WaitPost(() =>
        {
            SpawnCrew(raidMapUid, TileByGenerator(raidMapUid));
            foreach (var strip in strips)
                Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => strips.All(strip => !IsDistrictLive(raidMapUid, strip)));

        // Which of the two it is sent to first is not settled, and it may be the far one: across the raid and back.
        await WaitUntilRepaired(() => AllDistrictsLive(raidMapUid), capTicks: RepairCapTicks * 3);

        await Server.WaitAssertion(() =>
            Assert.That(strips.All(strip => IsDistrictLive(raidMapUid, strip)), Is.True, "done with one, it should go on to the other"));
    }
}
