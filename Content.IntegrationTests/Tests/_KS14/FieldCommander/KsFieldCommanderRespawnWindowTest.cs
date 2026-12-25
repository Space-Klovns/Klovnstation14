#nullable enable
using System;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.FieldCommander;
using Content.Server.GameTicking;
using Content.Shared._KS14.CCVar;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ClientGhostRespawnSystem = Content.Client._KS14.GhostRespawn.GhostRespawnSystem;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.FieldCommander;

/// <summary>
///     A field commander rule with a respawn window lets dead defenders respawn only shortly before the next wave,
///         and tells their ghosts when that is. While no wave is scheduled it lets them respawn or refuses, as the
///         window is set to.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFieldCommanderRespawnWindowComponent))]
public sealed class KsFieldCommanderRespawnWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Ids that exist only in the test prototypes below.
    private readonly EntProtoId _commanderRule = "KsTestFieldCommanderRespawnWindowRule";
    private readonly EntProtoId _closedCommanderRule = "KsTestFieldCommanderRespawnWindowClosedRule";
    private readonly EntProtoId _mob = "KsTestFieldCommanderRespawnWindowMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFieldCommanderRespawnWindowMob
  components:
  - type: MindContainer
  - type: MobState

- type: entity
  parent: BaseGameRule
  id: KsTestFieldCommanderRespawnWindowRule
  components:
  - type: KsFieldCommanderRule
    uplinkPrototype: null
    phases:
    # The next wave well after the window.
    - name: ks-fieldcommander-phase-probing
      start: 0
      waveInterval: 1000
      firstWaveDelay: 600
    # The next wave inside it.
    - name: ks-fieldcommander-phase-pressure
      start: 1
      waveInterval: 1000
      firstWaveDelay: 10
    # The next wave just past it, so the window opens a moment later.
    - name: ks-fieldcommander-phase-siege
      start: 2
      waveInterval: 1000
      firstWaveDelay: 32
    # No waves at all.
    - name: ks-fieldcommander-phase-final
      start: 3
      waveInterval: 0
  - type: KsFieldCommanderRespawnWindow
    window: 30

- type: entity
  parent: KsTestFieldCommanderRespawnWindowRule
  id: KsTestFieldCommanderRespawnWindowClosedRule
  components:
  - type: KsFieldCommanderRespawnWindow
    openWhileNoWaveScheduled: false
";

    /// <summary>
    ///     Checks the dead defender's respawn with no wave scheduled: allowed if <paramref name="openWithoutWave"/>,
    ///         else refused with no time to give; on the server, and in what its ghost was told.
    /// </summary>
    private async Task AssertNoWaveScheduled(ServerGhostRespawnSystem serverRespawn, ClientGhostRespawnSystem clientRespawn, bool openWithoutWave, string when)
    {
        await Server.WaitAssertion(() =>
        {
            var gate = serverRespawn.GetGate(ServerSession!);
            if (openWithoutWave)
            {
                Assert.That(gate, Is.Null, $"{when}: no wave scheduled, and the window allows that");
                return;
            }

            Assert.That(gate, Is.Not.Null, $"{when}: no wave scheduled, so refused");
            Assert.That(gate!.Value.OpensAt, Is.Null, $"{when}: with no time to give");
        });

        await Client.WaitAssertion(() =>
        {
            if (openWithoutWave)
                Assert.That(clientRespawn.LocalGate, Is.Null, $"{when}: and the ghost is told it may respawn");
            else
                Assert.That(clientRespawn.LocalGate is { OpensAt: null }, Is.True, $"{when}: and the ghost is told it is refused, with no time to give");
        });
    }

    /// <summary>
    ///     A dead defender, possessed by the test's player and waiting to respawn.
    /// </summary>
    private async Task<EntityUid> SpawnDeadDefender()
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, MapCoordinates.Nullspace);
            var mobStateSystem = SEntMan.System<MobStateSystem>();
            mobStateSystem.ChangeMobState(mob, MobState.Alive);
            var mindSystem = SEntMan.System<SharedMindSystem>();
            mindSystem.TransferTo(mindSystem.CreateMind(ServerSession!.UserId), mob);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead));
        await Pair.RunTicksSync(3);
        return mob;
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    public async Task RespawnIsAllowedOnlyInTheWindowBeforeTheNextWave([Values] bool openWithoutWave)
    {
        var commanderRule = openWithoutWave ? _commanderRule : _closedCommanderRule;
        var serverRespawn = SEntMan.System<ServerGhostRespawnSystem>();
        var clientRespawn = CEntMan.System<ClientGhostRespawnSystem>();
        var ruleSystem = SEntMan.System<KsFieldCommanderRuleSystem>();
        var ticker = SEntMan.System<GameTicker>();

        var mob = await SpawnDeadDefender();

        await Server.WaitAssertion(() => Assert.That(serverRespawn.GetGate(ServerSession!), Is.Null, "precondition: nothing holds it back without the rule"));

        EntityUid ruleUid = default;
        await Server.WaitPost(() => Assert.That(ticker.StartGameRule(commanderRule, out ruleUid), Is.True));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(
            SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid).OpenWhileNoWaveScheduled,
            Is.EqualTo(openWithoutWave),
            "precondition: the rule's window is set as this case needs"));
        await AssertNoWaveScheduled(serverRespawn, clientRespawn, openWithoutWave, "before the first wave");

        TimeSpan windowOpens = default;
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            var windowComponent = SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 0);
            windowOpens = ruleComponent.NextWaveTime - windowComponent.Window;
            Assert.That(SGameTiming.CurTime, Is.LessThan(windowOpens), "precondition: the next wave is past the window");
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(serverRespawn.GetGate(ServerSession!)?.OpensAt, Is.EqualTo(windowOpens),
            "refused until the window before the next wave opens"));
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate?.OpensAt, Is.EqualTo(windowOpens), "and the ghost is told when"));

        await Client.WaitPost(() => clientRespawn.RequestRespawn());
        await Pair.RunTicksSync(3);
        // Not "still pending": a real respawn leaves the dead body without a ghost, which starts a new timer at once.
        await Server.WaitAssertion(() => Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(mob), "so asking does nothing: not respawned"));

        // Into a phase with no waves, and back to one with them: the ghost is told each time.
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 3);
            Assert.That(ruleComponent.NextWaveTime, Is.EqualTo(TimeSpan.MaxValue), "precondition: no wave scheduled");
        });
        await Pair.RunTicksSync(3);
        await AssertNoWaveScheduled(serverRespawn, clientRespawn, openWithoutWave, "in a phase with no waves");

        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            var windowComponent = SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 0);
            windowOpens = ruleComponent.NextWaveTime - windowComponent.Window;
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate?.OpensAt, Is.EqualTo(windowOpens),
            "a wave scheduled again: the ghost is told when the window before it opens"));

        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            var windowComponent = SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 1);
            Assert.That(SGameTiming.CurTime, Is.GreaterThanOrEqualTo(ruleComponent.NextWaveTime - windowComponent.Window),
                "precondition: the next wave is inside the window");
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(serverRespawn.GetGate(ServerSession!), Is.Null, "allowed inside the window"));
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate, Is.Null, "and the ghost is told it opened"));

        // Closed again, opening by itself shortly: nothing calls for a refresh then, the opening time is enough.
        TimeSpan opensIn = default;
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            var windowComponent = SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 2);
            opensIn = ruleComponent.NextWaveTime - windowComponent.Window - SGameTiming.CurTime;
            Assert.That(opensIn, Is.GreaterThan(TimeSpan.Zero), "precondition: the next wave is just past the window");
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate, Is.Not.Null, "precondition: closed again"));

        var tickRate = (float)SGameTiming.TickRate;
        await Pair.RunTicksSync((int)MathF.Ceiling(((float)opensIn.TotalSeconds + 1f) * tickRate));
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate, Is.Null, "the ghost is told when the window opens with time"));

        await Server.WaitPost(() => ticker.EndGameRule(ruleUid));
        await Pair.RunTicksSync(3);
    }

    /// <summary>
    ///     The window's settings are read-only to VV, so <c>vvwrite</c> lands only through their registered paths, whose
    ///         setters tell a waiting ghost at once rather than whenever something else next refreshes it.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    public async Task VvWritesTellWaitingGhosts()
    {
        var clientRespawn = CEntMan.System<ClientGhostRespawnSystem>();
        var ruleSystem = SEntMan.System<KsFieldCommanderRuleSystem>();
        var ticker = SEntMan.System<GameTicker>();
        var consoleHost = Server.ResolveDependency<Robust.Shared.Console.IConsoleHost>();
        var componentName = nameof(KsFieldCommanderRespawnWindowComponent).Replace("Component", string.Empty);

        await SpawnDeadDefender();

        EntityUid ruleUid = default;
        TimeSpan untilWave = default;
        await Server.WaitPost(() =>
        {
            Assert.That(ticker.StartGameRule(_commanderRule, out ruleUid), Is.True);
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 0);
            untilWave = ruleComponent.NextWaveTime - SGameTiming.CurTime;
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate?.OpensAt, Is.Not.Null, "precondition: waiting for the window"));

        // A window longer than the wait for the next wave is open now.
        var window = untilWave + TimeSpan.FromSeconds(60);
        await Server.WaitPost(() => consoleHost.ExecuteCommand(
            $"vvwrite /entity/{ruleUid.Id}/{componentName}/{nameof(KsFieldCommanderRespawnWindowComponent.Window)} {(int)window.TotalSeconds}"));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid).Window,
            Is.EqualTo(TimeSpan.FromSeconds((int)window.TotalSeconds)), "vvwrite did not reach the window"));
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate, Is.Null, "a vvwrite opened the window, but the ghost was not told"));

        // No wave scheduled, and then refused while there is none.
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 3);
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate, Is.Null, "precondition: open while no wave is scheduled"));

        await Server.WaitPost(() => consoleHost.ExecuteCommand(
            $"vvwrite /entity/{ruleUid.Id}/{componentName}/{nameof(KsFieldCommanderRespawnWindowComponent.OpenWhileNoWaveScheduled)} false"));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid).OpenWhileNoWaveScheduled,
            Is.False, "vvwrite did not reach the setting"));
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate is { OpensAt: null }, Is.True,
            "a vvwrite closed respawning while no wave is scheduled, but the ghost was not told"));

        await Server.WaitPost(() => ticker.EndGameRule(ruleUid));
        await Pair.RunTicksSync(3);
    }

    /// <summary>
    ///     A paused commander's next wave comes no nearer, so nor does the window before it: a ghost waiting for it goes
    ///         on waiting, with no time to be told, and is told the new one on resuming.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    public async Task PausingHoldsTheWindowShut()
    {
        var serverRespawn = SEntMan.System<ServerGhostRespawnSystem>();
        var clientRespawn = CEntMan.System<ClientGhostRespawnSystem>();
        var ruleSystem = SEntMan.System<KsFieldCommanderRuleSystem>();
        var ticker = SEntMan.System<GameTicker>();
        await SpawnDeadDefender();

        EntityUid ruleUid = default;
        TimeSpan opensIn = default;
        await Server.WaitPost(() =>
        {
            Assert.That(ticker.StartGameRule(_commanderRule, out ruleUid), Is.True);
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            ruleSystem.SetPhase((ruleUid, ruleComponent, SEntMan.GetComponent<GameRuleComponent>(ruleUid)), 2);
            opensIn = ruleComponent.NextWaveTime - SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid).Window - SGameTiming.CurTime;
            Assert.That(opensIn, Is.GreaterThan(TimeSpan.Zero), "precondition: the window opens shortly");
            ruleSystem.SetPaused((ruleUid, ruleComponent), true);
        });

        // Past when it would have opened.
        await RunSeconds((float)opensIn.TotalSeconds + 1f);
        await Server.WaitAssertion(() =>
        {
            var gate = serverRespawn.GetGate(ServerSession!);
            Assert.That(gate, Is.Not.Null, "the window opened while the commander was paused");
            Assert.That(gate!.Value.OpensAt, Is.Null, "there is no telling when a paused window opens");
        });
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate is { OpensAt: null }, Is.True,
            "the ghost should be told it is refused, with no time to give"));

        TimeSpan windowOpens = default;
        await Server.WaitPost(() =>
        {
            var ruleComponent = SEntMan.GetComponent<KsFieldCommanderRuleComponent>(ruleUid);
            ruleSystem.SetPaused((ruleUid, ruleComponent), false);
            windowOpens = ruleComponent.NextWaveTime - SEntMan.GetComponent<KsFieldCommanderRespawnWindowComponent>(ruleUid).Window;
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(clientRespawn.LocalGate?.OpensAt, Is.EqualTo(windowOpens),
            "resumed, the ghost should be told when the window opens now"));

        await Server.WaitPost(() => ticker.EndGameRule(ruleUid));
        await Pair.RunTicksSync(3);
    }
}
