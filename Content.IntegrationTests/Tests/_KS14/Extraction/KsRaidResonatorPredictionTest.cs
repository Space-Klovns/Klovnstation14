#nullable enable
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The resonator console as a contractor's client sees it: whether the crew defend it is the server's, networked, so
///         the client refuses a defended console as the server does (one popup, no work begun) and starts the work at an
///         undefended one before the server hears of it. Mechanism test on its own console, its stage and defence set by
///         hand; the user is a real human, as it is what a player drives.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidResonatorControlSystem))]
public sealed class KsRaidResonatorPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsRaidResonatorControl
  id: KsTestRaidResonatorPredictionConsole
  components:
  - type: KsRaidResonatorControl
    abortDelay: 30
";

    private readonly EntProtoId _console = "KsTestRaidResonatorPredictionConsole";

    private static readonly EntProtoId HumanPrototype = "MobHuman";

    /// <summary>
    ///     Client ticks run after a click while the server stands still: what the client shows by then is its own.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    /// <summary>
    ///     Enough for the server to hear the click and its popup to come back.
    /// </summary>
    private const int RoundTripTicks = 10;

    private EntityUid _consoleUid;
    private EntityUid _userUid;

    [Test]
    public async Task ClientRefusesADefendedConsoleAsTheServerDoes()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _consoleUid = SEntMan.SpawnAtPosition(_console, testMap.GridCoords);
            _userUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords.Offset(new System.Numerics.Vector2(1f, 0f)));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _userUid);
        });

        await SetConsole(defended: true);
        var component = CComp<KsRaidResonatorControlComponent>(ToClientUid(_consoleUid));
        Assert.That(component.Defended, Is.True, "precondition: the client knows the console is defended");

        await ClientActivate(_consoleUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(_userUid)), Is.False, "the client should predict the refusal and start no work");
            Assert.That(CountLabels(component.DefendedLine), Is.EqualTo(1), "the client should say the console is defended at once");
        });

        await Pair.RunTicksSync(RoundTripTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(_userUid), Is.False, "the server should start no work either");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CountLabels(component.DefendedLine), Is.EqualTo(1), "the server's refusal should be matched to the client's, not shown again");
            Assert.That(CountLabels(component.StartAbortLine), Is.Zero, "no work should be said to begin");
        });

        // Control: the same click at an undefended console starts the work there before the server hears of it.
        await SetConsole(defended: false);
        await ClientActivate(_consoleUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(_userUid)), Is.True, "the client should predict the work starting at an undefended console");
        });
    }

    /// <summary>
    ///     The override running, the console defended or not, on the server, and both sides caught up.
    /// </summary>
    private async Task SetConsole(bool defended)
    {
        await Server.WaitPost(() =>
        {
            var consoleSystem = SEntMan.System<KsSharedRaidResonatorControlSystem>();
            var console = (_consoleUid, SComp<KsRaidResonatorControlComponent>(_consoleUid));
            var end = Server.ResolveDependency<IGameTiming>().CurTime + TimeSpan.FromMinutes(5);
            consoleSystem.SetStage(console, KsRaidResonatorControlStage.Running, end);
            consoleSystem.SetDefended(console, defended);
        });

        await Pair.RunTicksSync(RoundTripTicks);
    }

    private int CountLabels(LocId id)
    {
        var text = Client.ResolveDependency<ILocalizationManager>().GetString(id);
        return CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text == text);
    }

    /// <summary>
    ///     A use of <paramref name="targetUid"/> by the player, through the client's input system as a click goes.
    /// </summary>
    private async Task ClientActivate(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SComp<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
