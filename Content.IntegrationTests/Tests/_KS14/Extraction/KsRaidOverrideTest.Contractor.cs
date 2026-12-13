#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The contractor and admin halves of the early purge: a contractor at the console, and the admin start and stop commands.
/// </summary>
public sealed partial class KsRaidOverrideTest
{
    private async Task ContractorUsesTheConsole(EntityUid mapUid)
    {
        EntityUid contractorUid = default;
        await Server.WaitPost(() =>
        {
            contractorUid = SEntMan.SpawnEntity(_contractor, SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront);
            Server.System<SharedInteractionSystem>().InteractionActivate(contractorUid, ConsoleOf(mapUid));
        });

        _contractorUid = contractorUid;
        await Pair.RunTicksSync(1);
    }

    private EntityUid _contractorUid;

    [Test]
    public async Task AContractorCannotStopItAtADefendedConsole()
    {
        var (ruleUid, mapUid, crew, original) = await StartOverride(running: true);
        var end = PhaseEnd(ruleUid);
        var abortDelay = SComp<KsRaidResonatorControlComponent>(ConsoleOf(mapUid)).AbortDelay;

        await ContractorUsesTheConsole(mapUid);
        Assert.That(SComp<DoAfterComponent>(_contractorUid).DoAfters, Is.Empty, "no work should start at a console that is defended");
        await RunSeconds(Seconds(abortDelay) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "it should keep running");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end));
        Assert.That(PhaseEnd(ruleUid), Is.Not.EqualTo(original));
        Assert.That(crew, Is.Not.Empty);
    }

    [Test]
    public async Task AContractorWhoWorkedWhileTheCrewWereAwayFailsWhenTheyComeBack()
    {
        var (ruleUid, mapUid, crew, _) = await StartOverride(running: true);
        var end = PhaseEnd(ruleUid);
        var abortDelay = SComp<KsRaidResonatorControlComponent>(ConsoleOf(mapUid)).AbortDelay;

        await Move(crew, FarFromConsole(ruleUid, mapUid));
        await ContractorUsesTheConsole(mapUid);
        Assert.That(SComp<DoAfterComponent>(_contractorUid).DoAfters, Is.Not.Empty, "precondition: the contractor works at an undefended console");

        await Move(crew, SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront);
        await RunSeconds(Seconds(abortDelay) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "the crew back at the console should stop it being stopped");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end));
    }

    [Test]
    public async Task TheConsoleSurvivesAnyDamage()
    {
        var (_, mapUid) = await EnterRaid(_rule);
        var consoleUid = ConsoleOf(mapUid);
        var damage = new DamageSpecifier();
        damage.DamageDict.Add("Blunt", 100000);
        damage.DamageDict.Add("Heat", 100000);

        await Server.WaitPost(() => Server.System<DamageableSystem>().TryChangeDamage(consoleUid, damage, ignoreResistances: true));
        await Pair.RunTicksSync(SettleTicks);

        Assert.That(SEntMan.EntityExists(consoleUid), Is.True, "the console should still stand");
        Assert.That(SEntMan.IsQueuedForDeletion(consoleUid), Is.False);
    }

    [Test]
    public async Task OnlyAnArrivalWithTimeToGainStarts([Values] bool enough)
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var margin = TimeSpan.FromSeconds(5);
        var remaining = config.WindUp + config.Countdown + config.MinGain + (enough ? margin : -margin);
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining));
        var end = PhaseEnd(ruleUid);
        Probe.Clear();

        await Arrive(ruleUid, mapUid, 1, atConsole: true);
        if (enough)
        {
            Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "with the time, it winds up");
            await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(config.WindUp) + SlackSeconds, "and runs");
            return;
        }

        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Done), "with too little time it is given up for good");
        await RunSeconds(Seconds(config.WindUp) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Done));
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end), "the end is untouched");
        Assert.That(await Heard(), Is.Empty, "nothing is announced");
        Assert.That(Probe.Changed, Is.Empty);
    }

    [Test]
    public async Task ASquadThatIsOutOfTimeBeforeTheCoreIsNotCrew()
    {
        var (ruleUid, mapUid) = await EnterRaid(_slowRule);
        var responseState = SComp<KsRaidResponseStateComponent>(mapUid);
        var response = SComp<KsRaidResponseComponent>(ruleUid);

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidResponseSystem>().TryFire(mapUid), Is.True));
        await WaitFor(() => responseState.Squads.Count > 0 && responseState.Squads.All(squad => squad.Arrived), Seconds(response.Delay + response.TelegraphTime) + SlackSeconds * 3f,
            "the squads should settle where they are");
        await Pair.RunTicksSync(SettleTicks);

        Assert.That(Probe.Arrived, Is.Empty, "nobody reached the core");
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).Crew, Is.Empty);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Idle));
        Assert.That(await Heard(), Is.Empty);
    }

    [Test]
    public async Task AnAdminCanStartItAtOnceAndStopItAgain()
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var original = PhaseEnd(ruleUid);

        await AdminCommand("ks_raid_override status");
        await AdminCommand("ks_raid_override start");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "start runs it at once, with no crew and no wind-up");
        Assert.That(PhaseEnd(ruleUid) - Now, Is.LessThanOrEqualTo(config.Countdown));
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).OriginalEnd, Is.EqualTo(original));

        await AdminCommand("ks_raid_override status");
        await AdminCommand("ks_raid_override stop");
        await AssertStopped(ruleUid, mapUid, original, KsRaidOverrideStage.Aborted, "admin stop");
        Assert.That(await Heard(), Is.EqualTo(new[] { RunningMessage, LiftedMessage }));
    }

    private bool _admin;

    private async Task AdminCommand(string command)
    {
        if (!_admin)
        {
            await Server.WaitPost(() =>
            {
                var adminManager = Server.ResolveDependency<IAdminManager>();
                var session = Pair.Player!;
                adminManager.PromoteHost(session);
                if (!adminManager.IsAdmin(session))
                    adminManager.ReAdmin(session);
            });
            _admin = true;
        }

        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand(Pair.Player!, command));
        await Pair.RunTicksSync(SettleTicks);
    }
}
