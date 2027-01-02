#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client.Items;
using Content.Client.Verbs;
using Content.IntegrationTests.Tests.Helpers;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Weapons.Ranged.GunSwitching;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A gun with others in its slots fires the selected one: what comes next, what the client makes of the server's
///         choice, the ammo counter following it, and switching away from an empty one on letting go of the trigger.
/// </summary>
[TestOf(typeof(GunSwitchingSystem))]
public sealed class KsGunSwitchingTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string EmptyGun = "KsGunSwitchingTestGun";
    private const string LoadedGun = "KsGunSwitchingTestLoadedGun";
    private const string SpentGun = "KsGunSwitchingTestSpentGun";
    private const string Launcher = "KsGunSwitchingTestLauncher";
    private const string LaserGun = "KsGunSwitchingTestLaserGun";
    private const string LaserLauncher = "KsGunSwitchingTestLaserLauncher";
    private const string FillingLauncher = "KsGunSwitchingTestFillingLauncher";
    private const string FillingGun = "KsGunSwitchingTestFillingGun";
    private const string WieldedLauncher = "KsGunSwitchingTestWieldedLauncher";
    private const string SpentLauncher = "KsGunSwitchingTestSpentLauncher";

    private const string FirstSlot = "launcher1";
    private const string SecondSlot = "launcher2";
    private const string ThirdSlot = "launcher3";
    private const string FourthSlot = "launcher4";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: KsGunSwitchingTestCartridge
  categories: [ HideSpawnMenu ]
  components:
  - type: CartridgeAmmo
    proto: BulletPistol
    deleteOnSpawn: true

- type: entity
  id: KsGunSwitchingTestKeptCartridge
  categories: [ HideSpawnMenu ]
  components:
  - type: CartridgeAmmo
    proto: BulletPistol

- type: entity
  parent: BaseItem
  id: {Launcher}
  name: test launcher
  components:
  - type: Gun
    fireRate: 0.5
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BallisticAmmoProvider
    proto: KsGunSwitchingTestCartridge
    capacity: 1
    whitelist:
      components:
      - CartridgeAmmo
  - type: GunSwitchingTargetGun
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container

- type: entity
  parent: {Launcher}
  id: {FillingLauncher}
  components:
  - type: BallisticAmmoProvider
    mayTransfer: true

- type: entity
  parent: {Launcher}
  id: {WieldedLauncher}
  components:
  - type: Gun
    minAngle: 40
    maxAngle: 60
  - type: Wieldable
  - type: GunWieldBonus
    minAngle: -30
    maxAngle: -40

- type: entity
  parent: {Launcher}
  id: {SpentLauncher}
  components:
  - type: BallisticAmmoProvider
    proto: KsGunSwitchingTestKeptCartridge
    autoCycle: false

- type: entity
  parent: BaseItem
  id: {LaserLauncher}
  name: test laser launcher
  components:
  - type: Gun
    fireRate: 0.5
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BatteryAmmoProvider
    proto: BulletPistol
    fireCost: 100
  - type: Battery
    maxCharge: 300
    startingCharge: 300
  - type: GunSwitchingTargetGun

- type: entity
  parent: BaseItem
  id: {EmptyGun}
  name: test main gun
  components:
  - type: AmmoCounter
  - type: Gun
    fireRate: 10
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BallisticAmmoProvider
    proto: KsGunSwitchingTestCartridge
    capacity: 8
    whitelist:
      components:
      - CartridgeAmmo
  - type: GunSwitching
    slots:
    - {FirstSlot}
    - {SecondSlot}
    - {ThirdSlot}
    - {FourthSlot}
  - type: ItemSlots
    slots:
      {FirstSlot}:
        name: First
      {SecondSlot}:
        name: Second
      {ThirdSlot}:
        name: Third
      {FourthSlot}:
        name: Fourth
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container
      {FirstSlot}: !type:ContainerSlot
      {SecondSlot}: !type:ContainerSlot
      {ThirdSlot}: !type:ContainerSlot
      {FourthSlot}: !type:ContainerSlot

- type: entity
  parent: {EmptyGun}
  id: {FillingGun}
  components:
  - type: BallisticAmmoProvider
    mayTransfer: true

- type: entity
  parent: {EmptyGun}
  id: {LoadedGun}
  components:
  - type: ItemSlots
    slots:
      {FirstSlot}:
        name: First
        startingItem: {Launcher}
      {SecondSlot}:
        name: Second
      {ThirdSlot}:
        name: Third
        startingItem: {Launcher}
      {FourthSlot}:
        name: Fourth

- type: entity
  parent: {EmptyGun}
  id: {SpentGun}
  components:
  - type: ItemSlots
    slots:
      {FirstSlot}:
        name: First
        startingItem: {SpentLauncher}

- type: entity
  parent: {EmptyGun}
  id: {LaserGun}
  components:
  - type: ItemSlots
    slots:
      {FirstSlot}:
        name: First
        startingItem: {LaserLauncher}
";

    private GunSwitchingSystem ServerSwitching => SEntMan.System<GunSwitchingSystem>();
    private ItemSlotsSystem ServerSlots => SEntMan.System<ItemSlotsSystem>();

    #region Selection

    [Test]
    public async Task NextOptionGoesThroughFilledSlotsThenTheMainGun()
    {
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(LoadedGun, SEntMan.GetCoordinates(PlayerCoords));

            foreach (var expectedSlotId in new[] { FirstSlot, ThirdSlot })
            {
                Assert.That(ServerSwitching.TryGetNextOption(ServerGun(gunUid), out var option), Is.True);
                Assert.That(option, Is.EqualTo(new KsGunSwitchOption(expectedSlotId, SlotItem(gunUid, expectedSlotId))),
                    "the next option should be the next slot with a gun in it");
                Assert.That(ServerSwitching.TrySelectOption(gunUid, expectedSlotId), Is.True);
            }

            Assert.That(ServerSwitching.TryGetNextOption(ServerGun(gunUid), out var lastOption), Is.True,
                "after the last filled slot there should still be the main gun to go back to");
            Assert.That(lastOption, Is.EqualTo(default(KsGunSwitchOption)), "after the last filled slot should come the main gun");
        });
    }

    [Test]
    public async Task NothingComesNextWithEmptySlots()
    {
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(EmptyGun, SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(ServerSwitching.TryGetNextOption(ServerGun(gunUid), out _), Is.False,
                "the main gun with nothing in its slots has nothing to switch to");
        });
    }

    [Test]
    public async Task RemovingTheSelectedGunSelectsTheNext()
    {
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(LoadedGun, SEntMan.GetCoordinates(PlayerCoords));
            ServerSwitching.TrySelectOption(gunUid, FirstSlot);

            Assert.That(ServerSlots.TryEject(gunUid, FirstSlot, null, out _), Is.True);
            Assert.That(ServerGun(gunUid).Comp.SelectedSlotId, Is.EqualTo(ThirdSlot), "the next filled slot should be selected");

            Assert.That(ServerSlots.TryEject(gunUid, ThirdSlot, null, out _), Is.True);
            Assert.That(ServerGun(gunUid).Comp.SelectedSlotId, Is.Null, "the main gun should be selected after the last slot");
            Assert.That(ServerGun(gunUid).Comp.SelectedUid, Is.Null);
        });
    }

    /// <summary>
    ///     The client is told both that the selected gun is gone and what was selected instead, in one state. It must not
    ///         choose for itself on the way, whichever of the guns is older and so whichever's state comes first.
    /// </summary>
    [Test]
    public async Task ClientTakesTheServersChoiceWhenTheSelectedGunIsRemoved([Values] bool launchersFirst)
    {
        NetEntity gunNetEntity = default;
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords);
            var earlyLaunchers = launchersFirst ? SpawnLaunchers(coordinates) : default;
            var gunUid = SEntMan.SpawnEntity(EmptyGun, coordinates);
            var (firstUid, thirdUid) = launchersFirst ? earlyLaunchers : SpawnLaunchers(coordinates);

            Assert.That(ServerSlots.TryInsert(gunUid, FirstSlot, firstUid, null), Is.True);
            Assert.That(ServerSlots.TryInsert(gunUid, ThirdSlot, thirdUid, null), Is.True);
            Assert.That(ServerSwitching.TrySelectOption(gunUid, FirstSlot), Is.True);
            gunNetEntity = SEntMan.GetNetEntity(gunUid);
        });
        await RunTicks(5);
        await AssertSelectedOnBothSides(gunNetEntity, FirstSlot);

        await Server.WaitAssertion(() => Assert.That(ServerSlots.TryEject(ToServer(gunNetEntity), FirstSlot, null, out _), Is.True));
        await RunTicks(5);
        await AssertSelectedOnBothSides(gunNetEntity, ThirdSlot);
    }

    [Test]
    public async Task ClientTakesASelectionMadeAsTheGunSpawned()
    {
        NetEntity gunNetEntity = default;
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(LoadedGun, SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(ServerSwitching.TrySelectOption(gunUid, ThirdSlot), Is.True);
            gunNetEntity = SEntMan.GetNetEntity(gunUid);
        });
        await RunTicks(5);

        await AssertSelectedOnBothSides(gunNetEntity, ThirdSlot);
    }

    #endregion

    /// <summary>
    ///     A click the selected gun acts on is reported as handled, and one already handled never reaches it.
    /// </summary>
    [Test]
    public async Task SelectedGunHandlesAClickForItsGun()
    {
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords);
            var gunUid = SEntMan.SpawnEntity(EmptyGun, coordinates);
            var launcherUid = SEntMan.SpawnEntity(FillingLauncher, coordinates);
            var targetUid = SEntMan.SpawnEntity(Launcher, coordinates); // something to fill with rounds
            Assert.That(ServerSlots.TryInsert(gunUid, FirstSlot, launcherUid, null), Is.True);
            SEntMan.AddComponent<TestListenerComponent>(launcherUid);

            var unselectedEvent = new AfterInteractEvent(SPlayer, gunUid, targetUid, coordinates, true);
            SEntMan.EventBus.RaiseLocalEvent(gunUid, unselectedEvent);
            Assert.That(unselectedEvent.Handled, Is.False, "nothing but the launcher should handle this click, or this proves nothing");

            ServerSwitching.TrySelectOption(gunUid, FirstSlot);

            var alreadyHandledEvent = new AfterInteractEvent(SPlayer, gunUid, targetUid, coordinates, true) { Handled = true };
            SEntMan.EventBus.RaiseLocalEvent(gunUid, alreadyHandledEvent);
            AssertEvent<AfterInteractEvent>(launcherUid, count: 0);

            var clickEvent = new AfterInteractEvent(SPlayer, gunUid, targetUid, coordinates, true);
            SEntMan.EventBus.RaiseLocalEvent(gunUid, clickEvent);
            AssertEvent<AfterInteractEvent>(launcherUid);
            Assert.That(clickEvent.Handled, Is.True, "a click the selected gun handled should be handled for its gun too");
        });
    }

    /// <summary>
    ///     A main gun that would act on the click too leaves it to the selected gun.
    /// </summary>
    [Test]
    public async Task SelectedGunGetsAClickBeforeItsGun()
    {
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords);
            var gunUid = SEntMan.SpawnEntity(FillingGun, coordinates);
            var launcherUid = SEntMan.SpawnEntity(FillingLauncher, coordinates);
            var targetUid = SEntMan.SpawnEntity(Launcher, coordinates);
            Assert.That(ServerSlots.TryInsert(gunUid, FirstSlot, launcherUid, null), Is.True);
            SEntMan.AddComponent<TestListenerComponent>(launcherUid);

            var mainGunEvent = new AfterInteractEvent(SPlayer, gunUid, targetUid, coordinates, true);
            SEntMan.EventBus.RaiseLocalEvent(gunUid, mainGunEvent);
            Assert.That(mainGunEvent.Handled, Is.True, "the main gun should handle this click by itself, or this proves nothing");

            ServerSwitching.TrySelectOption(gunUid, FirstSlot);
            SEntMan.EventBus.RaiseLocalEvent(gunUid, new AfterInteractEvent(SPlayer, gunUid, targetUid, coordinates, true));
            AssertEvent<AfterInteractEvent>(launcherUid);
        });
    }

    /// <summary>
    ///     A selected gun counts as wielded, and shoots like it.
    /// </summary>
    [Test]
    public async Task SelectedGunTakesItsWieldBonus()
    {
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords);
            var gunUid = SEntMan.SpawnEntity(EmptyGun, coordinates);
            var launcherUid = SEntMan.SpawnEntity(WieldedLauncher, coordinates);
            Assert.That(ServerSlots.TryInsert(gunUid, FirstSlot, launcherUid, null), Is.True);
            var launcherGunComponent = SEntMan.GetComponent<GunComponent>(launcherUid);
            var unselectedAngle = launcherGunComponent.MaxAngleModified;
            var wieldedAngle = launcherGunComponent.MaxAngle + SEntMan.GetComponent<GunWieldBonusComponent>(launcherUid).MaxAngle;
            Assert.That(unselectedAngle.EqualsApprox(wieldedAngle), Is.False, "the wield bonus should make a difference, or this proves nothing");

            ServerSwitching.TrySelectOption(gunUid, FirstSlot);
            var selectedAngle = launcherGunComponent.MaxAngleModified;
            Assert.That(selectedAngle.EqualsApprox(wieldedAngle), Is.True, "the selected gun should have its wielded spread");

            ServerSwitching.DeselectCurrent(gunUid);
            var deselectedAngle = launcherGunComponent.MaxAngleModified;
            Assert.That(deselectedAngle.EqualsApprox(unselectedAngle), Is.True, "the gun should lose its wielded spread once deselected");
        });
    }

    /// <summary>
    ///     The control the status panel collected shows the selected gun's rounds, without being collected again, whether
    ///         the player switched or the server did. The launcher is a battery gun, whose counter is another kind of
    ///         control than the main gun's.
    /// </summary>
    [Test]
    public async Task CounterFollowsTheSelectedGun([Values] bool switchedByServer)
    {
        var gunNetEntity = await HoldGun(LaserGun);
        var gunUid = ToServer(gunNetEntity);
        var launcherNetEntity = SEntMan.GetNetEntity(SlotItem(gunUid, FirstSlot))!.Value;
        var mainRounds = Rounds(gunUid);
        var launcherRounds = Rounds(ToServer(launcherNetEntity));
        Assert.That(mainRounds, Is.Not.EqualTo(launcherRounds), "the two counts need to be told apart");

        Control? panelControl = null;
        await Client.WaitPost(() =>
        {
            var ev = new ItemStatusCollectMessage();
            CEntMan.EventBus.RaiseLocalEvent(ToClient(gunNetEntity), ev, broadcast: true);
            panelControl = ev.Controls.Single();
        });
        await AssertPanelShows(mainRounds, "the main gun's rounds to start");

        await Switch(launcherNetEntity);
        await AssertSelectedOnBothSides(gunNetEntity, FirstSlot);
        await AssertPanelShows(launcherRounds, "the launcher's rounds once it is selected");

        await RequestShot(launcherNetEntity);
        Assert.That(Rounds(ToServer(launcherNetEntity)), Is.EqualTo(launcherRounds - 1), "the launcher should have fired");
        await AssertPanelShows(launcherRounds - 1, "one round fewer once the launcher fired");

        await Switch(gunNetEntity);
        await AssertSelectedOnBothSides(gunNetEntity, null);
        await AssertPanelShows(mainRounds, "the main gun's rounds once it is selected again");
        return;

        async Task AssertPanelShows(int rounds, string message)
        {
            await Client.WaitAssertion(() => Assert.That(KsAmmoCounterStateTest.RoundsDrawn(panelControl!), Is.EqualTo(rounds),
                $"the panel should show {message}"));
        }

        async Task Switch(NetEntity toNetEntity)
        {
            if (!switchedByServer)
            {
                await SwitchByVerb(gunNetEntity, toNetEntity);
                return;
            }

            await Server.WaitPost(() =>
            {
                if (toNetEntity == gunNetEntity)
                    ServerSwitching.DeselectCurrent(gunUid);
                else
                    ServerSwitching.TrySelectOption(gunUid, FirstSlot);
            });
            await RunTicks(5);
        }
    }

    #region Auto-switch

    [Test]
    public async Task EmptiedLauncherSwitchesOnlyIfThePlayerWantsIt([Values] bool autoSwitch)
    {
        if (autoSwitch) // off is the default, and is left at it
            await EnableAutoSwitch();

        var (gunNetEntity, launcherNetEntity) = await HoldWithLauncherSelected(SpentGun);
        await RequestShot(launcherNetEntity);

        // It keeps its spent round, which its ammo count includes, and is no less empty for it.
        Assert.That(Rounds(ToServer(launcherNetEntity)), Is.EqualTo(1), "the launcher should still hold its round");
        Assert.That(SGun.KsHasLiveAmmo(ToServer(launcherNetEntity)), Is.False, "the round should be spent");
        await AssertSelectedOnBothSides(gunNetEntity, autoSwitch ? null : FirstSlot);
    }

    [Test]
    public async Task AutoSwitchPassesOverAnEmptyLauncherToALoadedOne()
    {
        await EnableAutoSwitch();
        var (gunNetEntity, launcherNetEntity) = await HoldWithLauncherSelected(LoadedGun);
        await Server.WaitAssertion(() =>
        {
            var emptyLauncherUid = SEntMan.SpawnEntity(Launcher, SEntMan.GetCoordinates(PlayerCoords));
            SGun.SetBallisticUnspawned((emptyLauncherUid, SEntMan.GetComponent<BallisticAmmoProviderComponent>(emptyLauncherUid)), 0);
            Assert.That(ServerSlots.TryInsert(ToServer(gunNetEntity), SecondSlot, emptyLauncherUid, null), Is.True);
        });
        await RunTicks(5);

        await RequestShot(launcherNetEntity);
        await AssertSelectedOnBothSides(gunNetEntity, ThirdSlot);
    }

    /// <summary>
    ///     The main gun is full-auto: switched to with the button still down, it would fire.
    /// </summary>
    [Test]
    public async Task HeldTriggerDoesNotFireTheMainGun()
    {
        await EnableAutoSwitch();
        var (gunNetEntity, launcherNetEntity) = await HoldWithLauncherSelected(SpentGun);
        var gunUid = ToServer(gunNetEntity);
        var mainRounds = Rounds(gunUid);

        // The test client's mouse is nowhere, so once the launcher could fire again it would let go by itself. All this
        //      fits well within the launcher's cooldown.
        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Down);
        await RequestShot(launcherNetEntity, ticks: 1);
        for (var i = 0; i < 10; i++)
        {
            // As the client does each tick the button is down: whatever gun is selected now.
            NetEntity aimedNetEntity = default;
            await Client.WaitPost(() => aimedNetEntity = CEntMan.GetNetEntity(CEntMan.System<SharedGunSystem>().KsGetSwitchedGunUid(ToClient(gunNetEntity))));
            await RequestShot(aimedNetEntity, ticks: 1);
        }

        Assert.That(SGun.KsHasLiveAmmo(ToServer(launcherNetEntity)), Is.False, "the launcher should have fired");
        Assert.That(Rounds(gunUid), Is.EqualTo(mainRounds), "the main gun should not fire while the button is still down from the launcher");
        await AssertSelectedOnBothSides(gunNetEntity, FirstSlot);

        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Up);
        await RunTicks(5);

        await AssertSelectedOnBothSides(gunNetEntity, null);
        Assert.That(Rounds(gunUid), Is.EqualTo(mainRounds), "the main gun should not fire on letting go");
    }

    [Test]
    public async Task EmptiedMainGunStaysSelected()
    {
        await EnableAutoSwitch();
        var gunNetEntity = await HoldGun(LoadedGun);
        var gunUid = ToServer(gunNetEntity);
        await Server.WaitPost(() => SGun.SetBallisticUnspawned((gunUid, SEntMan.GetComponent<BallisticAmmoProviderComponent>(gunUid)), 1));
        await RunTicks(5);

        await RequestShot(gunNetEntity);
        Assert.That(Rounds(gunUid), Is.Zero, "the main gun should have fired its last round");
        await AssertSelectedOnBothSides(gunNetEntity, null);
    }

    #endregion

    private (EntityUid First, EntityUid Third) SpawnLaunchers(EntityCoordinates coordinates)
        => (SEntMan.SpawnEntity(Launcher, coordinates), SEntMan.SpawnEntity(Launcher, coordinates));

    private Entity<GunSwitchingComponent> ServerGun(EntityUid gunUid) => (gunUid, SEntMan.GetComponent<GunSwitchingComponent>(gunUid));

    private EntityUid? SlotItem(EntityUid gunUid, string slotId) => ServerSlots.GetItemOrNull(gunUid, slotId);

    private int Rounds(EntityUid gunUid) => SGun.GetAmmoCount(gunUid);

    private async Task EnableAutoSwitch()
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.GunAutoSwitchWhenEmpty, true));
        await RunTicks(5);
    }

    private async Task<NetEntity> HoldGun(string gunPrototype)
    {
        var gunNetEntity = await PlaceInHands(gunPrototype);
        await SetCombatMode(true);
        await RunSeconds(1f); // the pickup cooldown
        return gunNetEntity;
    }

    private async Task<(NetEntity Gun, NetEntity Launcher)> HoldWithLauncherSelected(string gunPrototype)
    {
        var gunNetEntity = await HoldGun(gunPrototype);
        var launcherNetEntity = SEntMan.GetNetEntity(SlotItem(ToServer(gunNetEntity), FirstSlot))!.Value;
        await SwitchByVerb(gunNetEntity, launcherNetEntity);
        await AssertSelectedOnBothSides(gunNetEntity, FirstSlot);
        return (gunNetEntity, launcherNetEntity);
    }

    /// <summary>
    ///     Picks the verb switching to <paramref name="toNetEntity"/> as the player, predicted.
    /// </summary>
    private async Task SwitchByVerb(NetEntity gunNetEntity, NetEntity toNetEntity)
    {
        await Client.WaitAssertion(() =>
        {
            var gunUid = ToClient(gunNetEntity);
            var text = Loc.GetString(CEntMan.GetComponent<GunSwitchingComponent>(gunUid).SwitchMessage, ("gun", ToClient(toNetEntity)));
            var verbSystem = CEntMan.System<VerbSystem>();
            var verb = verbSystem.GetLocalVerbs(gunUid, CPlayer, typeof(AlternativeVerb)).FirstOrDefault(verb => verb.Text == text);
            Assert.That(verb, Is.Not.Null, $"the gun should have a verb \"{text}\"");
            verbSystem.ExecuteVerb(gunUid, verb!);
        });
        await RunTicks(5);
    }

    /// <summary>
    ///     A real shot request from the client. With no button down, the client itself lets go of the trigger right after.
    /// </summary>
    private async Task RequestShot(NetEntity gunNetEntity, int ticks = 10)
    {
        var coordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(SPlayer, new Vector2(10f, 0f)));
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestShootEvent
        {
            Gun = gunNetEntity,
            Coordinates = coordinates,
        }));
        await RunTicks(ticks);
    }

    private async Task AssertSelectedOnBothSides(NetEntity gunNetEntity, string? slotId)
    {
        NetEntity? selectedNetEntity = null;
        await Server.WaitAssertion(() =>
        {
            var gun = ServerGun(ToServer(gunNetEntity));
            Assert.That(gun.Comp.SelectedSlotId, Is.EqualTo(slotId), "the wrong slot is selected on the server");
            Assert.That(gun.Comp.SelectedUid, Is.EqualTo(slotId == null ? null : SlotItem(gun, slotId)), "the selected gun is not the one in the slot");
            selectedNetEntity = SEntMan.GetNetEntity(gun.Comp.SelectedUid);
        });

        await Client.WaitAssertion(() =>
        {
            var gunSwitchingComponent = CEntMan.GetComponent<GunSwitchingComponent>(ToClient(gunNetEntity));
            Assert.That(gunSwitchingComponent.SelectedSlotId, Is.EqualTo(slotId), "the client selected another slot than the server");
            Assert.That(CEntMan.GetNetEntity(gunSwitchingComponent.SelectedUid), Is.EqualTo(selectedNetEntity), "the client selected another gun than the server");

            var query = CEntMan.AllEntityQueryEnumerator<ActiveGunSwitchingTargetComponent>();
            while (query.MoveNext(out var activeUid, out _))
            {
                Assert.That(CEntMan.GetNetEntity(activeUid), Is.EqualTo(selectedNetEntity), "the client let another gun than the selected one fire");
            }
        });
    }
}

public sealed partial class KsAfterInteractListenerSystem : TestListenerSystem<AfterInteractEvent>;
