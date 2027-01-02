#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Hallucinations;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Systems.Actions;
using Content.Client.Weapons.Melee;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.Mobs.Components;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Actions.Events;
using Content.Shared.CombatMode;
using Content.Shared.Input;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     Input, attacks and targeted actions aimed at a figure only this player sees never name it to the server.
/// </summary>
[TestFixture]
[TestOf(typeof(KsHallucinationInteractionSystem))]
public sealed class KsHallucinationInteractionTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _figure = "KsHallucinationTouchFigure";
    private readonly EntProtoId _target = "KsHallucinationTouchTarget";
    private readonly EntProtoId _toucher = "KsHallucinationTouchMob";
    private readonly EntProtoId _action = "KsHallucinationTouchAction";

    // The sprites and click bounds are what lets a headless client find these under the cursor.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsHallucinationTouchFigure
  parent: KsBasePrivateFigure
  components:
  - type: Sprite
    drawdepth: Mobs
    sprite: Objects/Fun/bikehorn.rsi
    state: icon
  - type: Clickable
    bounds:
      all: -0.5,-0.5,0.5,0.5

- type: entity
  id: KsHallucinationTouchTarget
  components:
  - type: Sprite
    drawdepth: FloorObjects
    sprite: Objects/Fun/bikehorn.rsi
    state: icon
  - type: Clickable
    bounds:
      all: -0.5,-0.5,0.5,0.5

- type: entity
  id: KsHallucinationTouchMob
  parent: KsHallucinationTestMob
  components:
  - type: Actions
  - type: CombatMode
  - type: Sprite
  - type: MeleeWeapon
    attackRate: 0.1
    damage:
      types:
        Blunt: 1

- type: entity
  id: KsHallucinationTouchAction
  components:
  - type: Action
    checkCanInteract: false
    checkConsciousness: false
  - type: TargetAction
    checkCanAccess: false
    range: -1
  - type: EntityTargetAction
    event: !type:KsHallucinationTestActionEvent
";

    private KsHallucinationRequestListenerSystem ServerRequests => SEntMan.System<KsHallucinationRequestListenerSystem>();
    private KsHallucinationRequestListenerSystem ClientRequests => CEntMan.System<KsHallucinationRequestListenerSystem>();
    private InputSystem ClientInputSystem => CEntMan.System<InputSystem>();

    private static IEnumerable<BoundKeyFunction> TouchingKeys =>
    [
        EngineKeyFunctions.Use,
        ContentKeyFunctions.AltActivateItemInWorld,
        ContentKeyFunctions.ActivateItemInWorld,
        ContentKeyFunctions.TryPullObject,
    ];

    [TestCaseSource(nameof(TouchingKeys))]
    public async Task TouchingAFigureSendsNothingAndItVanishes(BoundKeyFunction key)
    {
        await SetUpMapsAsync(zoned: false);
        await LayFloorAsync(Zone, 4);
        await SpawnPlayerAsync();
        var targetUid = await SpawnAsync(At(Zone, 1f), prototype: _target);
        var figureUid = await SpawnFigureAsync(At(Zone, -1f));
        var clientTargetUid = Pair.ToClientUid(targetUid);

        await ClearRequestsAsync();
        await PressAsync(key, clientTargetUid);
        await ReleaseAsync(key, clientTargetUid);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(ServerRequests.Inputs, Is.Not.Empty, "the control: a real entity"));

        await ClearRequestsAsync();
        await PressAsync(key, figureUid);
        await ReleaseAsync(key, figureUid);
        await Pair.RunTicksSync(Pair.SecondsToTicks(1f));

        await Server.WaitAssertion(() => Assert.That(ServerRequests.Inputs, Is.Empty, "input on a figure was sent"));
        await Client.WaitAssertion(() => Assert.That(CEntMan.EntityExists(figureUid), Is.False, "the figure is still there"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LightAttackGoesThroughAFigure(bool somethingBehind)
    {
        var (playerUid, targetUid, cursor) = await SetUpAttackAsync(somethingBehind);

        await Client.WaitPost(() =>
        {
            var coordinates = CEntMan.System<SharedTransformSystem>().ToCoordinates(cursor);
            InvokeMelee("ClientLightAttack",
                CPlayer, cursor, coordinates, CPlayer, CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var expected = targetUid is { } uid ? SEntMan.GetNetEntity(uid) : (NetEntity?)null;
            Assert.That(ServerRequests.LightAttacks, Has.Count.EqualTo(1), "no attack was sent");
            Assert.That(ServerRequests.LightAttacks[0].Target, Is.EqualTo(expected), "what the attack names");
            Assert.That(SEntMan.GetComponent<MeleeWeaponComponent>(playerUid).NextAttack,
                Is.GreaterThan(SGameTiming.CurTime),
                "the server did not swing");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DisarmGoesThroughAFigure(bool somethingBehind)
    {
        var (_, targetUid, cursor) = await SetUpAttackAsync(somethingBehind);

        await Client.WaitPost(() =>
        {
            var coordinates = CEntMan.System<SharedTransformSystem>().ToCoordinates(cursor);
            InvokeMelee("ClientDisarm", CPlayer, cursor, coordinates);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var expected = targetUid is { } uid ? SEntMan.GetNetEntity(uid) : (NetEntity?)null;
            Assert.That(ServerRequests.Disarms, Has.Count.EqualTo(1), "no shove was sent");
            Assert.That(ServerRequests.Disarms[0].Target, Is.EqualTo(expected), "what the shove names");
        });
    }

    /// <summary>
    ///     The alt-attack of a creature that shoves what it is aimed at, and swings otherwise. Which it does is decided
    ///         where the cursor is read, so this gives the system a cursor and holds the button.
    /// </summary>
    [Test]
    public async Task ShoveOrSwingShovesWhatIsBehindAFigure()
    {
        var (playerUid, targetUid, cursor) = await SetUpAttackAsync(somethingBehind: true);
        await Server.WaitPost(() =>
        {
            SEntMan.AddComponent<KsShoveOrSwingComponent>(playerUid);
            SEntMan.AddComponent<MobStateComponent>(targetUid!.Value);
        });
        await Pair.RunTicksSync(5);

        var melee = CEntMan.System<MeleeWeaponSystem>();
        var eyeField = typeof(MeleeWeaponSystem).GetField("_eyeManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var eyeManager = eyeField.GetValue(melee);

        var fakeEyeManager = DispatchProxy.Create<IEyeManager, CursorEyeManager>();
        ((CursorEyeManager)(object)fakeEyeManager).Cursor = cursor;
        try
        {
            await Client.WaitPost(() => eyeField.SetValue(melee, fakeEyeManager));
            await PressAsync(EngineKeyFunctions.UseSecondary, Pair.ToClientUid(targetUid!.Value));
            await Pair.RunTicksSync(5);
            await ReleaseAsync(EngineKeyFunctions.UseSecondary, Pair.ToClientUid(targetUid.Value));
        }
        finally
        {
            await Client.WaitPost(() => eyeField.SetValue(melee, eyeManager));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerRequests.Disarms, Is.Not.Empty, "the figure turned the shove into a swing");
            Assert.That(ServerRequests.Disarms[0].Target, Is.EqualTo(SEntMan.GetNetEntity(targetUid!.Value)));
        });
    }

    [Test]
    public async Task TargetedActionFindsNoTargetInAFigure()
    {
        await SetUpMapsAsync(zoned: false);
        await LayFloorAsync(Zone, 4);
        var playerUid = await SpawnPlayerAsync();
        var targetUid = await SpawnAsync(At(Zone, 1f), prototype: _target);
        await Server.WaitPost(() => SEntMan.System<SharedActionsSystem>().AddAction(playerUid, _action));
        await Pair.RunTicksSync(10);
        var figureUid = await SpawnFigureAsync(At(Zone, -1f));
        var clientTargetUid = Pair.ToClientUid(targetUid);

        await ClearRequestsAsync();
        await TargetActionAsync();
        await PressAsync(EngineKeyFunctions.Use, clientTargetUid);
        await ReleaseAsync(EngineKeyFunctions.Use, clientTargetUid);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(ServerRequests.Actions, Has.Count.EqualTo(1), "the control: a real entity"));

        await ClearRequestsAsync();
        await TargetActionAsync();
        await PressAsync(EngineKeyFunctions.Use, figureUid);
        // A predicted request is raised on the client as it is sent, before the server gets to choke on it.
        await Client.WaitAssertion(() => Assert.That(ClientRequests.Actions, Is.Empty, "the action took a figure as its target"));
        await ReleaseAsync(EngineKeyFunctions.Use, figureUid);
        await Pair.RunTicksSync(Pair.SecondsToTicks(1f));

        await Server.WaitAssertion(() => Assert.That(ServerRequests.Actions, Is.Empty));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.EntityExists(figureUid), Is.True, "the click belonged to the action, not to the figure"));
    }

    /// <summary>
    ///     A player in combat mode with a figure next to them, over a real entity if <paramref name="somethingBehind"/>.
    /// </summary>
    private async Task<(EntityUid Player, EntityUid? Target, MapCoordinates Cursor)> SetUpAttackAsync(bool somethingBehind)
    {
        await SetUpMapsAsync(zoned: false);
        await LayFloorAsync(Zone, 4);
        var playerUid = await SpawnPlayerAsync();
        await Server.WaitPost(() => SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(playerUid, true));

        EntityUid? targetUid = somethingBehind ? await SpawnAsync(At(Zone, 1f), prototype: _target) : null;
        var figureUid = await SpawnFigureAsync(At(Zone, 1f));
        await Pair.RunTicksSync(10);

        var cursor = MapCoordinates.Nullspace;
        await Client.WaitAssertion(() =>
        {
            cursor = CEntMan.System<SharedTransformSystem>().GetMapCoordinates(figureUid);
            var clicked = ((GameplayStateBase)Client.ResolveDependency<IStateManager>().CurrentState).GetClickedEntity(cursor);
            Assert.That(clicked, Is.EqualTo(figureUid), "the figure is not what is under the cursor");
        });
        await ClearRequestsAsync();
        return (playerUid, targetUid, cursor);
    }

    /// <summary>
    ///     A headless client has no cursor to swing at, so this calls what the swing calls once it has read one.
    /// </summary>
    private void InvokeMelee(string method, params object[] arguments)
    {
        typeof(MeleeWeaponSystem)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(CEntMan.System<MeleeWeaponSystem>(), arguments);
    }

    /// <summary>
    ///     The player, with the client on the game screen: it is where clicks find what is under them.
    /// </summary>
    private async Task<EntityUid> SpawnPlayerAsync()
    {
        var playerUid = await SpawnAsync(At(Zone), ServerSession, _toucher);
        await Client.WaitPost(() => Client.ResolveDependency<IStateManager>().RequestStateChange<GameplayState>());
        await Pair.RunTicksSync(5);
        return playerUid;
    }

    private async Task<EntityUid> SpawnFigureAsync(EntityCoordinates serverCoordinates)
    {
        EntityUid figureUid = default;
        var coordinates = SEntMan.GetNetCoordinates(serverCoordinates);
        await Client.WaitPost(() => figureUid = CEntMan.SpawnAttachedTo(_figure, CEntMan.GetCoordinates(coordinates)));
        await Pair.RunTicksSync(3);
        return figureUid;
    }

    /// <summary>
    ///     Starts picking a target for the player's action, as clicking it on the hotbar does.
    /// </summary>
    private async Task TargetActionAsync()
    {
        await Client.WaitPost(() =>
        {
            var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ActionUIController>();

            // Starting over would put it down first, which is harmless.
            var action = CEntMan.System<SharedActionsSystem>()
                .GetActions(CPlayer)
                .Single(action => CEntMan.GetComponent<MetaDataComponent>(action).EntityPrototype?.ID == _action.Id);
            Entity<ActionComponent, TargetActionComponent> targetAction =
                (action, action, CEntMan.GetComponent<TargetActionComponent>(action));
            typeof(ActionUIController)
                .GetMethod("StartTargeting", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(controller, [targetAction]);
        });
    }

    private Task PressAsync(BoundKeyFunction key, EntityUid cursorUid) => SetKeyAsync(key, BoundKeyState.Down, cursorUid);

    private Task ReleaseAsync(BoundKeyFunction key, EntityUid cursorUid) => SetKeyAsync(key, BoundKeyState.Up, cursorUid);

    private async Task SetKeyAsync(BoundKeyFunction key, BoundKeyState state, EntityUid cursorUid)
    {
        await Client.WaitPost(() =>
        {
            var function = Client.ResolveDependency<IInputManager>().NetworkBindMap.KeyFunctionID(key);
            var coordinates = CEntMan.GetComponent<TransformComponent>(cursorUid.IsValid() ? cursorUid : CPlayer).Coordinates;
            var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction, function)
            {
                State = state,
                Coordinates = coordinates,
                Uid = cursorUid,
            };
            ClientInputSystem.HandleInputCommand(ClientPlayerManager.LocalSession, key, message);
        });
    }

    private IPlayerManager ClientPlayerManager => Client.ResolveDependency<IPlayerManager>();
    private EntityUid CPlayer => ClientPlayerManager.LocalEntity!.Value;

    private async Task ClearRequestsAsync()
    {
        await Server.WaitPost(() => ServerRequests.Clear());
        await Client.WaitPost(() => ClientRequests.Clear());
    }
}

/// <summary>
///     An eye manager that only knows where the cursor is.
/// </summary>
[Virtual]
public class CursorEyeManager : DispatchProxy
{
    public MapCoordinates Cursor;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        return targetMethod!.Name == nameof(IEyeManager.PixelToMap) ? Cursor : null;
    }
}

public sealed partial class KsHallucinationTestActionEvent : EntityTargetActionEvent;

/// <summary>
///     Keeps what a client asks of the server.
/// </summary>
public sealed partial class KsHallucinationRequestListenerSystem : EntitySystem
{
    public readonly List<FullInputCmdMessage> Inputs = new();
    public readonly List<LightAttackEvent> LightAttacks = new();
    public readonly List<DisarmAttackEvent> Disarms = new();
    public readonly List<RequestPerformActionEvent> Actions = new();

    public void Clear()
    {
        Inputs.Clear();
        LightAttacks.Clear();
        Disarms.Clear();
        Actions.Clear();
    }

    [SubscribeNetworkEvent]
    private void OnInput(FullInputCmdMessage message) => Inputs.Add(message);

    [EventSubscription]
    private void OnLightAttack(LightAttackEvent message) => LightAttacks.Add(message);

    [EventSubscription]
    private void OnDisarm(DisarmAttackEvent message) => Disarms.Add(message);

    [EventSubscription]
    private void OnAction(RequestPerformActionEvent message) => Actions.Add(message);
}
