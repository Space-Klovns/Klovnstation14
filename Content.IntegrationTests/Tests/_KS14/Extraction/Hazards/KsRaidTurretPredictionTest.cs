#nullable enable
using System.Linq;
using Content.Client.Popups;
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
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The turret console as a connected player's client sees it: using it starts the do-after on the client before
///         the server has run a tick since the click, the client gives the result's line itself as the do-after ends
///         (once, the server's matched to it), and the result reaches the client's console, turret lamp and screen; a
///         mode the server sets on its own reaches the client too. Mechanism test, on the turret tests' own console and
///         turret.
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

        // The user is told what they are doing as it starts, before the server has had its say.
        Assert.That(await CountLabels(SComp<KsRaidTurretConsoleComponent>(consoleUid).StartOffLine), Is.EqualTo(1),
            "the client should tell the user, once, what the do-after they started is doing");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(mobUid), Is.False, "precondition: the server has not ticked since the click, so what the client shows is its own");
            Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(KsRaidTurretMode.Armed));
        });

        // The server takes the click and runs on; the client, ahead of it, ends the do-after and gives the line first.
        var doAfterEnd = TimeSpan.Zero;
        for (var tick = 0; tick < clientTicks && doAfterEnd == TimeSpan.Zero; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                if (SComp<DoAfterComponent>(mobUid).DoAfters.Values.FirstOrDefault() is { } doAfter)
                    doAfterEnd = doAfter.StartTime + doAfter.Args.Delay;
            });
        }

        Assert.That(doAfterEnd, Is.Not.EqualTo(TimeSpan.Zero), "precondition: the server has started the do-after");

        var offLine = SComp<KsRaidTurretConsoleComponent>(consoleUid).OffLine;
        for (var tick = 0; tick < clientTicks && await CountLabels(offLine) == 0; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(await ServerTime(), Is.LessThan(doAfterEnd), "the client should give the console's line as its own do-after ends, before the server's does");
        Assert.That(await CountLabels(offLine), Is.EqualTo(1), "the client should give the console's line once");

        // The server finishes it, and the client has the result: console, turret, lamp and screen, the line still once.
        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(KsRaidTurretMode.Off), "the server should have set it");
        });
        Assert.That(await CountLabels(offLine), Is.EqualTo(1), "the server's line should be matched to the client's, not shown twice");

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

    /// <summary>
    ///     A mode the server sets with nobody at the console (as the raid sends the turrets rogue) reaches a connected
    ///         client: the console's and the turret's. Nothing is predicted here, so only the server's state carries it.
    /// </summary>
    [Test]
    public async Task ServerSetModeReachesTheClient()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid consoleUid = default, turretUid = default;
        await Server.WaitPost(() =>
        {
            consoleUid = SEntMan.SpawnAtPosition(_consolePrototype, testMap.GridCoords);
            turretUid = SEntMan.SpawnAtPosition(_turretPrototype, testMap.GridCoords);
            SEntMan.System<SharedKsRaidTurretSystem>().Link(
                (consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)),
                (turretUid, SComp<KsRaidTurretComponent>(turretUid)));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, SEntMan.SpawnAtPosition(_humanPrototype, testMap.GridCoords));
        });
        await Pair.RunTicksSync(20);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidTurretConsoleComponent>(ToClientUid(consoleUid)).Mode, Is.Not.EqualTo(KsRaidTurretMode.Rogue),
                "precondition: the client's console is not rogue yet");
        });

        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedKsRaidTurretSystem>().SetMode((consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)), KsRaidTurretMode.Rogue);
        });
        await Pair.RunTicksSync(20);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidTurretConsoleComponent>(ToClientUid(consoleUid)).Mode, Is.EqualTo(KsRaidTurretMode.Rogue),
                "the server's mode should reach the client's console");
            Assert.That(CComp<KsRaidTurretComponent>(ToClientUid(turretUid)).Mode, Is.EqualTo(KsRaidTurretMode.Rogue),
                "the server's mode should reach the client's turret");
        });
    }

    private async Task<TimeSpan> ServerTime()
    {
        var now = TimeSpan.Zero;
        await Server.WaitPost(() => now = Server.ResolveDependency<IGameTiming>().CurTime);
        return now;
    }

    /// <summary>
    ///     World popups showing on the client with the line's text.
    /// </summary>
    private async Task<int> CountLabels(LocId line)
    {
        var count = 0;
        await Client.WaitPost(() =>
        {
            var text = Client.ResolveDependency<ILocalizationManager>().GetString(line);
            count = CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text == text);
        });
        return count;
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
