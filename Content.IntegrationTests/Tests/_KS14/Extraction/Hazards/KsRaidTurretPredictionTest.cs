#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The turret console as a connected player's client sees it: using it starts the do-after on the client before
///         the server has run a tick since the click (the server alone finishes it), and the result reaches the
///         client's console, turret lamp and screen. Mechanism test, on the turret tests' own console and turret.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsRaidTurretSystem))]
public sealed class KsRaidTurretPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _turretPrototype = "KsRaidTurretTestTurret";
    private readonly EntProtoId _consolePrototype = "KsRaidTurretTestConsole";
    private readonly EntProtoId _humanPrototype = "MobHuman";

    [Test]
    public async Task ConsoleIsPredicted()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid consoleUid = default, turretUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            consoleUid = SEntMan.SpawnAtPosition(_consolePrototype, testMap.GridCoords);
            SEntMan.System<Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem>().SetNeedsPower(consoleUid, false);
            turretUid = SEntMan.SpawnAtPosition(_turretPrototype, testMap.GridCoords);
            SEntMan.System<SharedKsRaidTurretSystem>().Link(
                (consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)),
                (turretUid, SComp<KsRaidTurretComponent>(turretUid)));
            mobUid = SEntMan.SpawnAtPosition(_humanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        await Pair.RunTicksSync(20);
        var toggleSeconds = (float) SComp<KsRaidTurretConsoleComponent>(consoleUid).ToggleDelay.TotalSeconds;
        var clientTicks = (int) Math.Ceiling(toggleSeconds * Client.ResolveDependency<IGameTiming>().TickRate) + 3;

        await ClientActivate(consoleUid);
        await Client.WaitRunTicks(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.True, "the client should predict the do-after starting");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(mobUid), Is.False, "precondition: the server has not ticked since the click, so what the client shows is its own");
            Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(KsRaidTurretMode.Armed));
        });

        // The do-after is finished by the server, and the client has the result: console, turret, lamp and screen.
        await Pair.RunTicksSync(clientTicks + 20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(KsRaidTurretMode.Off), "the server should have set it");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidTurretConsoleComponent>(ToClientUid(consoleUid)).Mode, Is.EqualTo(KsRaidTurretMode.Off));
            Assert.That(CComp<KsRaidTurretComponent>(ToClientUid(turretUid)).Mode, Is.EqualTo(KsRaidTurretMode.Off));
            Assert.That(CComp<PointLightComponent>(ToClientUid(turretUid)).Enabled, Is.False, "the client should show the lamp dark");
            Assert.That(
                CEntMan.System<SharedAppearanceSystem>().TryGetData<KsRaidTurretMode>(ToClientUid(consoleUid), KsRaidTurretConsoleVisuals.Mode, out var shown) && shown == KsRaidTurretMode.Off,
                Is.True,
                "the client should show the new mode on the screen");
        });
    }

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
