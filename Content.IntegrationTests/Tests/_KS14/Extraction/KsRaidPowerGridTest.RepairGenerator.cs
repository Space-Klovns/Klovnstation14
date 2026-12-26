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

        // Watched from the switch on: it is sent at once, and may be done before the districts have drained.
        var nearWent = false;
        var otherWent = false;
        await WaitUntilRepaired(() =>
        {
            nearWent |= OnAJob(byGenerator);
            otherWent |= OnAJob(bySector);
            return SComp<KsPowerSwitchComponent>(generatorUid).On && AllDistrictsLive(raidMapUid);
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

        var relayClosedFirst = false;
        await WaitUntilRepaired(() =>
        {
            relayClosedFirst |= SComp<KsPowerSwitchComponent>(strip.Relay).On && !SComp<KsPowerSwitchComponent>(generatorUid).On;
            return SComp<KsPowerSwitchComponent>(generatorUid).On && SComp<KsPowerSwitchComponent>(strip.Relay).On && AllDistrictsLive(raidMapUid);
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
    ///         generator that is across the map. Whoever switches the generator on has walked to it.
    /// </summary>
    [Test]
    public async Task AGeneratorGoingOffDuringARelayActIsSwitchedOnOnlyFromBesideIt()
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);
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

        var distance = float.MaxValue;
        await WaitUntilRepaired(() =>
        {
            if (!SComp<KsPowerSwitchComponent>(generatorUid).On)
                return false;

            distance = MathF.Min(DistanceBetween(near, generatorUid), DistanceBetween(far, generatorUid));
            return true;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "someone should go and switch it on");
            Assert.That(distance, Is.LessThanOrEqualTo(SComp<KsNpcRepairCrewComponent>(near).ReachRange), "it was switched on from beside it");
        });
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
            Assert.That(OnAJob(near), Is.False);
            Assert.That(OnAJob(far), Is.False);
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

        await Pair.RunTicksSync(1);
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
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false) && (OnAJob(near) || OnAJob(far)));
        await Server.WaitAssertion(() =>
            Assert.That(OnAJob(near) || OnAJob(far), Is.True, "precondition: one is sent for the generator"));

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, true));
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(OnAJob(near), Is.False, "nothing left for it to do");
            Assert.That(OnAJob(far), Is.False);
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

    /// <summary>
    ///     A power cut from afar is not the crew's to undo, whatever it was doing: only a later move of the generator's
    ///         switch, a player's or a remote restore, puts the facility back in its hands.
    /// </summary>
    [Test]
    public async Task ARemoteCutStandsAgainstACrewMemberOnARelayJob([Values] bool remoteRestore)
    {
        var (near, far, strip, raidMapUid) = await SetUpCrewAtSector(1);
        var generatorUid = Generator(raidMapUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await WaitUntil(() => HasJob(near, strip));
        await Server.WaitAssertion(() => Assert.That(HasJob(near, strip), Is.True, "precondition: one is on a relay job"));

        await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on: false), Is.True));
        // As long as any repair is given to happen: the generator must not come on in it.
        await WaitUntilRepaired(() => SComp<KsPowerSwitchComponent>(generatorUid).On);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.False, "nobody may undo a remote cut");
            Assert.That(OnAJob(near), Is.False, "the job it was on is over");
            Assert.That(OnAJob(far), Is.False);
        });

        // A restore from afar closes the relays itself: open one again afterwards. By hand, the relay is still open.
        if (remoteRestore)
        {
            await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on: true), Is.True));
            await WaitUntil(() => AllDistrictsLive(raidMapUid));
            await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
            await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        }
        else
        {
            await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, true));
        }

        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "with the generator on again the relay is the crew's to close"));
    }

    /// <summary>
    ///     A relay opened while the generator was unbolted raises nothing when the generator is bolted down again, if no
    ///         other district can come back with it (<paramref name="othersWrecked"/>).
    /// </summary>
    [Test]
    public async Task ARelayOpenedWhileTheGeneratorWasUnboltedIsClosedOnceItIsBolted([Values] bool othersWrecked)
    {
        var (_, _, strip, raidMapUid) = await SetUpCrewAtSector(1);
        var generatorUid = Generator(raidMapUid);
        var transformSystem = Server.System<SharedTransformSystem>();

        await Server.WaitPost(() =>
        {
            transformSystem.Unanchor(generatorUid);
            if (!othersWrecked)
                return;

            foreach (var other in SComp<KsRaidPowerGridComponent>(raidMapUid).Strips.Values)
            {
                if (other.District != strip.District)
                    SEntMan.DeleteEntity(other.Relay);
            }
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await Pair.RunSeconds(5);
        await Server.WaitPost(() => Assert.That(transformSystem.AnchorEntity((generatorUid, SComp<TransformComponent>(generatorUid))), Is.True));

        await WaitUntilRepaired(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(strip.Relay).On, Is.True, "the relay should be closed in the end");
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.True);
        });
    }

    /// <summary>
    ///     The generator off, every district dark and one of the two sent: then a few ticks, so that nothing the
    ///         districts going dark asked of the dispatcher is still to come.
    /// </summary>
    private async Task SwitchGeneratorOffAndSettle(EntityUid raidMapUid, EntityUid near, EntityUid far)
    {
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(Generator(raidMapUid), false));
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false) && (OnAJob(near) || OnAJob(far)));
        await Pair.RunTicksSync(5);
    }

    /// <summary>
    ///     Deleted alive, the member sent raises no change of mob state.
    /// </summary>
    [Test]
    public async Task WhenTheOneSentForTheGeneratorIsDeletedAColleagueSwitchesItOn()
    {
        var (near, far, _, raidMapUid) = await SetUpCrewAtSector(1);
        var generatorUid = Generator(raidMapUid);
        await SwitchGeneratorOffAndSettle(raidMapUid, near, far);

        await Server.WaitPost(() =>
        {
            Assert.That(OnAJob(near) != OnAJob(far), Is.True, "precondition: one is sent for the generator");
            SEntMan.DeleteEntity(OnAJob(near) ? near : far);
        });

        await WaitUntilRepaired(() => AllDistrictsLive(raidMapUid));
        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "the colleague should switch it on"));
    }

    [Test]
    public async Task AJobEndsWhenTheGeneratorIsDestroyedUnderIt()
    {
        var (near, far, _, raidMapUid) = await SetUpCrewAtSector(1);
        var generatorUid = Generator(raidMapUid);
        await SwitchGeneratorOffAndSettle(raidMapUid, near, far);
        await Server.WaitAssertion(() =>
            Assert.That(OnAJob(near) || OnAJob(far), Is.True, "precondition: one is sent for the generator"));

        await Server.WaitPost(() => SEntMan.DeleteEntity(generatorUid));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(OnAJob(near), Is.False, "there is nothing left to do, and it goes back to its post");
            Assert.That(OnAJob(far), Is.False);
        });
    }

    [Test]
    public async Task OnlyOneCrewMemberTurnsToTheGeneratorWhenItGoesOffUnderTwoRelayJobs()
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        KsRaidStrip[] strips = [FirstSectorStrip(gridComponent), gridComponent.Strips[KsRaidDistricts.Belt]];
        var generatorUid = Generator(raidMapUid);
        var crew = new EntityUid[strips.Length];
        await Server.WaitPost(() =>
        {
            for (var index = 0; index < strips.Length; index++)
                crew[index] = SpawnCrew(raidMapUid, FreeTilesNear(raidMapUid, strips[index])[0]);

            foreach (var strip in strips)
                Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => crew.All(OnAJob));
        await Server.WaitAssertion(() => Assert.That(crew.All(OnAJob), Is.True, "precondition: two relay jobs"));

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false));
        var mostAtOnce = 0;
        await WaitUntilRepaired(() =>
        {
            var repairCrewSystem = Server.System<KsNpcRepairCrewSystem>();
            mostAtOnce = Math.Max(mostAtOnce, crew.Count(uid => repairCrewSystem.TryGetNextStep(uid, out var step) && step.Target == generatorUid));
            return SComp<KsPowerSwitchComponent>(generatorUid).On;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "the generator should be switched back on");
            Assert.That(mostAtOnce, Is.EqualTo(1), "one for the generator, not every member with a job");
        });
    }

    [Test]
    public async Task AGeneratorSwitchedOffByHandInTheDarkIsSwitchedOnAgain()
    {
        var raidMapUid = await MakeRaid(1);
        var generatorUid = Generator(raidMapUid);

        // Every district dark with nobody there to send.
        await Server.WaitPost(() =>
        {
            foreach (var strip in SComp<KsRaidPowerGridComponent>(raidMapUid).Strips.Values)
                Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false);
        });
        await WaitUntil(() => AllDistrictsLive(raidMapUid, live: false));

        await Server.WaitPost(() =>
        {
            SpawnCrew(raidMapUid, TileByGenerator(raidMapUid));
            Server.System<KsPowerSwitchSystem>().SetOn(generatorUid, false);
        });
        await WaitUntilRepaired(() => SComp<KsPowerSwitchComponent>(generatorUid).On);

        await Server.WaitAssertion(() =>
            Assert.That(SComp<KsPowerSwitchComponent>(generatorUid).On, Is.True, "switched off in the dark, it is still someone's job"));
    }
}
