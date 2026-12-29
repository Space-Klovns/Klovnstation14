#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.SalvageTablet;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SalvageTablet;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Access.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Materials;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SalvageTablet;

/// <summary>
///     What the client makes of the S.P.A.M.: its windows, and the tablet showing on an ore bag.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSalvageTabletBoundUserInterface))]
[TestOf(typeof(KsLatheRequestPopup))]
public sealed class KsSalvageTabletUiTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId SalvageId = "SalvageIDCard";
    private static readonly EntProtoId TabletPrototype = "KsSalvageTablet";
    private static readonly EntProtoId OreBag = "OreBag";
    private const string BagSlot = "ks_salvage_tablet";
    private const string BagLayer = "tablet";
    private static readonly EntProtoId Silo = "MachineMaterialSilo";
    private static readonly ProtoId<MaterialPrototype> Steel = "Steel";

    private T[] OpenWindows<T>() where T : BaseWindow
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
            .OfType<T>()
            .Where(window => window.IsOpen)
            .ToArray();
    }

    /// <summary>
    ///     The order window is a window of its own. When the server closed the tablet - as it does whenever the tablet
    ///         leaves the active hand - it used to stay on screen, wired to an interface that was gone, and its order
    ///         button did nothing until the tablet was opened again.
    /// </summary>
    [Test]
    public async Task TheOrderWindowClosesWithTheTablet()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        var userUid = EntityUid.Invalid;
        var tabletUid = EntityUid.Invalid;

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            userUid = SEntMan.SpawnEntity(Human, coordinates);
            tabletUid = SEntMan.SpawnEntity(TabletPrototype, coordinates);
            var cardUid = SEntMan.SpawnEntity(SalvageId, coordinates);
            Assert.That(handsSystem.TryPickupAnyHand(userUid, tabletUid), Is.True);
            Assert.That(handsSystem.TryPickupAnyHand(userUid, cardUid), Is.True);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);

            var tablet = new Entity<KsSalvageTabletComponent>(tabletUid, SEntMan.GetComponent<KsSalvageTabletComponent>(tabletUid));
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(tablet, userUid), Is.True);
        });
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(tabletUid, KsSalvageTabletUiKey.Key, userUid), Is.True);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var windows = OpenWindows<KsSalvageTabletWindow>();
            Assert.That(windows, Has.Length.EqualTo(1), "precondition: the tablet's window is open");
            windows[0].ShowOrders();
            Assert.That(OpenWindows<KsSalvageTabletOrderWindow>(), Has.Length.EqualTo(1), "precondition: the order window is open");
        });

        await Server.WaitPost(() => SEntMan.System<SharedUserInterfaceSystem>().CloseUi(tabletUid, KsSalvageTabletUiKey.Key));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(OpenWindows<KsSalvageTabletWindow>(), Is.Empty, "precondition: the server closed the tablet");
            Assert.That(OpenWindows<KsSalvageTabletOrderWindow>(), Is.Empty, "The order window must close with the tablet it orders through.");
        });
    }

    /// <summary>
    ///     A task's X, pressed as a player would: the card opens the task, and its X throws it away on the server once the
    ///         second press confirms it. The first press only asks.
    /// </summary>
    [Test]
    public async Task TheXOnATaskDropsIt()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        var userUid = EntityUid.Invalid;
        var tabletUid = EntityUid.Invalid;
        var cardUid = EntityUid.Invalid;

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            userUid = SEntMan.SpawnEntity(Human, coordinates);
            tabletUid = SEntMan.SpawnEntity(TabletPrototype, coordinates);
            cardUid = SEntMan.SpawnEntity(SalvageId, coordinates);
            Assert.That(handsSystem.TryPickupAnyHand(userUid, tabletUid), Is.True);
            Assert.That(handsSystem.TryPickupAnyHand(userUid, cardUid), Is.True);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);

            var tablet = new Entity<KsSalvageTabletComponent>(tabletUid, SEntMan.GetComponent<KsSalvageTabletComponent>(tabletUid));
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(tablet, userUid), Is.True);
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(tabletUid, KsSalvageTabletUiKey.Key, userUid), Is.True);
        });
        await Pair.RunTicksSync(10);

        KsSalvageTabletTaskCard? card = null;
        await Client.WaitAssertion(() =>
        {
            var windows = OpenWindows<KsSalvageTabletWindow>();
            Assert.That(windows, Has.Length.EqualTo(1), "precondition: the tablet's window is open");
            card = FindDescendant<KsSalvageTabletTaskCard>(windows[0]);
            Assert.That(card, Is.Not.Null, "precondition: the tablet shows a task");
        });
        await Press(card!);

        KsTguiConfirmButton? dropButton = null;
        await Client.WaitAssertion(() =>
        {
            var taskWindows = OpenWindows<KsSalvageTabletTaskWindow>();
            Assert.That(taskWindows, Has.Length.EqualTo(1), "precondition: pressing the card opens the task");
            dropButton = taskWindows[0].FindControl<KsTguiConfirmButton>("DropButton");
            Assert.That(dropButton.Disabled, Is.False, "precondition: nothing has been dropped yet");
        });
        await Press(dropButton!);
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<KsMinerAccountComponent>(cardUid).NextDropTime, Is.EqualTo(TimeSpan.Zero),
                "The first press must only ask, not drop the task.");
        });
        await Client.WaitAssertion(() => Assert.That(dropButton!.Armed, Is.True, "The first press must arm the X."));

        await Press(dropButton!);
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<KsMinerAccountComponent>(cardUid).NextDropTime, Is.GreaterThan(TimeSpan.Zero),
                "Pressing the X must drop the task and start the cooldown.");
        });
    }

    private static T? FindDescendant<T>(Control control) where T : Control
    {
        foreach (var child in control.Children)
        {
            if (child is T found)
                return found;

            if (FindDescendant<T>(child) is { } deeper)
                return deeper;
        }

        return null;
    }

    private async Task Press(Control control)
    {
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, new ScreenCoordinates(control.GlobalPixelPosition, default),
                true, Vector2.Zero, Vector2.Zero);
            await Client.DoGuiEvent(control, args);
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     The cart is where an order is put together: adding goes through it, and it is capped per product.
    /// </summary>
    [Test]
    public async Task TheCartHoldsWhatIsAdded()
    {
        await Client.WaitAssertion(() =>
        {
            var window = new KsSalvageTabletOrderWindow();
            var productId = CProtoMan.EnumeratePrototypes<KsSalvageProductPrototype>().First().ID;
            window.UpdateState(points: 0, rank: 0, nextOrderTime: default, maxAmount: 2);

            window.ChangeAmount(productId, 1);
            window.ChangeAmount(productId, 1);
            window.ChangeAmount(productId, 1);
            Assert.That(window.Cart[productId], Is.EqualTo(2), "The cart must stop at the most of one product an order can hold.");

            window.ChangeAmount(productId, -2);
            Assert.That(window.Cart, Is.Empty, "A product taken down to none must leave the cart.");
        });
    }

    [Test]
    public async Task ATabletOnAnOreBagShows()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        var bagUid = EntityUid.Invalid;
        var tabletUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            bagUid = SEntMan.SpawnEntity(OreBag, coordinates);
            tabletUid = SEntMan.SpawnEntity(TabletPrototype, coordinates);
        });
        await Pair.RunTicksSync(10);

        bool LayerVisible()
        {
            var clientBagUid = ToClientUid(bagUid);
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientBagUid);
            return CEntMan.System<SpriteSystem>().LayerMapTryGet((clientBagUid, spriteComponent), BagLayer, out var layer, logMissing: false) &&
                   spriteComponent[layer].Visible;
        }

        await Client.WaitAssertion(() => Assert.That(LayerVisible(), Is.False, "A bag with no tablet must not show one."));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(bagUid, BagSlot, tabletUid, user: null), Is.True);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() => Assert.That(LayerVisible(), Is.True, "A tablet attached to the bag must show on it."));
    }

    /// <summary>
    ///     The menu a right click on a lathe recipe opens. The click itself, and choosing the entry, need a mouse,
    ///         which a headless client has none of.
    /// </summary>
    [Test]
    public async Task TheLatheMenuAsksOnlyWhenTheRecipeIsShort()
    {
        await Client.WaitAssertion(() =>
        {
            var shortPopup = new KsLatheRequestPopup(canRequest: true, () => { });
            Assert.That(shortPopup.RequestButton.Disabled, Is.False, "A recipe short of materials must be able to ask for them.");

            var enoughPopup = new KsLatheRequestPopup(canRequest: false, () => { });
            Assert.That(enoughPopup.RequestButton.Disabled, Is.True, "A recipe that can be made has nothing to ask for.");

            var waitingPopup = new KsLatheRequestPopup(canRequest: true, () => { }, cooldownLeft: () => TimeSpan.FromSeconds(30));
            Assert.That(waitingPopup.RequestButton.Disabled, Is.True, "A lathe waiting out its last request can't ask yet.");
            Assert.That(waitingPopup.RequestButton.Text,
                Is.EqualTo(Robust.Shared.Localization.Loc.GetString("ks-salvage-tablet-request-button-wait",
                    ("time", KsTguiTimeDisplay.FormatTime(TimeSpan.FromSeconds(30))))),
                "The menu must say how long the lathe has to wait.");
        });
    }

    /// <summary>
    ///     The tablet's state colours and its bare - and + are style classes, so each theme's sheet must carry them: a class
    ///         only one sheet styles is unstyled under the other, with nothing to say so.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EachThemeStylesTheTabletsClasses(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);

        PanelContainer? requestedRow = null;
        Label? requestedText = null;
        PanelContainer? trackedOutline = null;
        KsTguiButton? amountButton = null;
        PanelContainer? lowRow = null;
        PanelContainer? plainRow = null;
        Label? plainText = null;
        PanelContainer? plainOutline = null;
        Control? root = null;
        await Client.WaitPost(() =>
        {
            root = new BoxContainer
            {
                Children =
                {
                    (requestedRow = new PanelContainer
                    {
                        StyleClasses = { KsSalvageTabletStyleClasses.MaterialRow, KsSalvageTabletStyleClasses.Requested },
                    }),
                    (requestedText = new Label { StyleClasses = { KsSalvageTabletStyleClasses.Requested } }),
                    (trackedOutline = new PanelContainer
                    {
                        StyleClasses = { KsSalvageTabletStyleClasses.CardOutline, KsSalvageTabletStyleClasses.Tracked },
                    }),
                    (amountButton = new KsTguiButton
                    {
                        Color = KsTguiColor.Transparent,
                        StyleClasses = { KsSalvageTabletStyleClasses.AmountButton },
                    }),
                    (lowRow = new PanelContainer
                    {
                        StyleClasses = { KsSalvageTabletStyleClasses.MaterialRow, KsSalvageTabletStyleClasses.Low },
                    }),
                    // The same without the state's class.
                    (plainRow = new PanelContainer { StyleClasses = { KsSalvageTabletStyleClasses.MaterialRow } }),
                    (plainText = new Label()),
                    (plainOutline = new PanelContainer { StyleClasses = { KsSalvageTabletStyleClasses.CardOutline } }),
                },
            };
            Client.ResolveDependency<IUserInterfaceManager>().PopupRoot.AddChild(root);
        });

        await Client.WaitAssertion(() =>
        {
            root!.ForceRunStyleUpdate();

            Color? Border(Control control) =>
                control.TryGetStyleProperty<StyleBox>(PanelContainer.StylePropertyPanel, out var box) && box is StyleBoxFlat flat
                    ? flat.BorderColor
                    : null;

            Color? TextColor(Control control) => control.TryGetStyleProperty<Color>(Label.StylePropertyFontColor, out var color) ? color : null;

            var requestedColor = Border(requestedRow!);
            var trackedColor = Border(trackedOutline!);
            Assert.Multiple(() =>
            {
                Assert.That(requestedColor, Is.Not.Null.And.Not.EqualTo(Border(plainRow!)), "An asked-for material must be outlined in a colour of its own.");
                Assert.That(Border(lowRow!), Is.Not.EqualTo(requestedColor).And.Not.EqualTo(Border(plainRow!)),
                    "A material that is running low must not look like one that was asked for, nor like any other.");
                Assert.That(TextColor(requestedText!), Is.EqualTo(requestedColor).And.Not.EqualTo(TextColor(plainText!)),
                    "An asked-for material's text must be in the same colour as its outline.");
                Assert.That(trackedColor, Is.Not.Null.And.Not.EqualTo(Border(plainOutline!)).And.Not.EqualTo(requestedColor),
                    "A tracked task must be outlined in a colour of its own.");

                if (tgui)
                {
                    Assert.That(requestedColor, Is.EqualTo(KsTguiPalettes.Average), "Under tgui an asked-for material is the palette's average colour.");
                    Assert.That(trackedColor, Is.EqualTo(KsTguiPalettes.Good), "Under tgui a tracked task is the palette's good colour.");
                }

                // Under tgui it is a transparent tgui button; under Baron its class takes the plate away.
                if (!tgui)
                {
                    Assert.That(amountButton!.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var buttonBox) ? buttonBox : null,
                        Is.TypeOf<StyleBoxEmpty>(), "Baron must give the cart's - and + no plate.");
                }
            });

            root.Orphan();
        });
    }

    private sealed class OpenTablet
    {
        public EntityUid UserUid;
        public EntityUid TabletUid;
        public EntityUid CardUid;
        public EntityUid SiloUid;
    }

    /// <summary>
    ///     A salvager holding a tablet logged in with their ID, open on their screen, beside a silo.
    /// </summary>
    private async Task<OpenTablet> OpenLoggedInTabletAsync()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        var scene = new OpenTablet();

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            scene.UserUid = SEntMan.SpawnEntity(Human, coordinates);
            scene.TabletUid = SEntMan.SpawnEntity(TabletPrototype, coordinates);
            scene.CardUid = SEntMan.SpawnEntity(SalvageId, coordinates);
            scene.SiloUid = SEntMan.SpawnEntity(Silo, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            Assert.That(handsSystem.TryPickupAnyHand(scene.UserUid, scene.TabletUid), Is.True);
            Assert.That(handsSystem.TryPickupAnyHand(scene.UserUid, scene.CardUid), Is.True);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, scene.UserUid);

            var tablet = new Entity<KsSalvageTabletComponent>(scene.TabletUid, SEntMan.GetComponent<KsSalvageTabletComponent>(scene.TabletUid));
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(tablet, scene.UserUid), Is.True);
        });
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(scene.TabletUid, KsSalvageTabletUiKey.Key, scene.UserUid), Is.True);
        });
        await Pair.RunTicksSync(10);
        return scene;
    }

    private BoundUserInterfaceState? ServerState(OpenTablet scene)
    {
        return SEntMan.GetComponent<UserInterfaceComponent>(scene.TabletUid).States.GetValueOrDefault(KsSalvageTabletUiKey.Key);
    }

    private void SendFromClient(OpenTablet scene, BoundUserInterfaceMessage message)
    {
        var clientTabletUid = CEntMan.GetEntity(SEntMan.GetNetEntity(scene.TabletUid));
        Assert.That(CEntMan.System<UserInterfaceSystem>().TryGetOpenUi<KsSalvageTabletBoundUserInterface>(clientTabletUid, KsSalvageTabletUiKey.Key, out var boundUserInterface),
            Is.True, "precondition: the client has the tablet open");
        boundUserInterface!.SendMessage(message);
    }

    /// <summary>
    ///     The state carries end times, so the client counts down by itself: an open tablet is sent nothing while nothing
    ///         changes, and is sent a state as soon as something it shows does, here the silo.
    /// </summary>
    [Test]
    public async Task AnOpenTabletIsSentStateOnlyWhenItChanges()
    {
        var scene = await OpenLoggedInTabletAsync();
        BoundUserInterfaceState? before = null;
        await Server.WaitAssertion(() =>
        {
            before = ServerState(scene);
            Assert.That(before, Is.Not.Null, "precondition: the open tablet was sent a state");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerState(scene), Is.SameAs(before), "Time passing must not resend the tablet's state.");
            Assert.That(SEntMan.System<SharedMaterialStorageSystem>().TryChangeMaterialAmount(scene.SiloUid, Steel, 100), Is.True,
                "precondition: the silo takes steel");
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerState(scene), Is.Not.SameAs(before), "A change to the silo must reach the open tablet.");
        });
    }

    /// <summary>
    ///     A tablet left logged in must not let just anyone spend for its salvager: every message but logging in and out
    ///         takes salvage access, checked when it arrives.
    /// </summary>
    [Test]
    public async Task MessagesFromSomeoneWithoutAccessAreRefused()
    {
        var scene = await OpenLoggedInTabletAsync();
        var tasks = Array.Empty<ProtoId<KsSalvageTaskPrototype>>();
        await Server.WaitAssertion(() =>
        {
            tasks = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid).Tasks.Select(task => task.Task).ToArray();
            Assert.That(tasks, Has.Length.AtLeast(2), "precondition: the account has two tasks to track");
        });

        await Client.WaitPost(() => SendFromClient(scene, new KsSalvageTabletTrackTaskMessage(tasks[0])));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var account = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid);
            Assert.That(account.Tasks.Single(task => task.Task == tasks[0]).Tracked, Is.True, "precondition: a salvager's message is taken");

            // The same card, with its access gone.
            SEntMan.GetComponent<AccessComponent>(scene.CardUid).Tags.Clear();
        });

        await Client.WaitPost(() => SendFromClient(scene, new KsSalvageTabletTrackTaskMessage(tasks[1])));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var account = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid);
            Assert.That(account.Tasks.Single(task => task.Task == tasks[1]).Tracked, Is.False,
                "A message from someone without salvage access must be refused.");
        });
    }

    /// <summary>
    ///     The client shows a task as dropped at once, and only a state from the server puts it back: a refusal must send
    ///         one, or the window goes on showing something that never happened.
    /// </summary>
    [Test]
    public async Task ARefusedDropPutsTheTaskBack()
    {
        var scene = await OpenLoggedInTabletAsync();
        var taskCount = 0;
        await Server.WaitPost(() =>
        {
            taskCount = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid).Tasks.Count;
            SEntMan.GetComponent<AccessComponent>(scene.CardUid).Tags.Clear();
        });

        KsSalvageTabletTaskCard? card = null;
        await Client.WaitAssertion(() =>
        {
            card = FindDescendant<KsSalvageTabletTaskCard>(OpenWindows<KsSalvageTabletWindow>().Single());
            Assert.That(card, Is.Not.Null, "precondition: the tablet shows a task");
        });
        await Press(card!);

        KsTguiConfirmButton? dropButton = null;
        await Client.WaitPost(() => dropButton = OpenWindows<KsSalvageTabletTaskWindow>().Single().FindControl<KsTguiConfirmButton>("DropButton"));
        await Press(dropButton!); // asks
        await Pair.RunTicksSync(10);
        await Press(dropButton!); // drops
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(OpenWindows<KsSalvageTabletTaskWindow>(), Is.Empty, "precondition: the client showed the task as dropped");

            var clientTabletUid = CEntMan.GetEntity(SEntMan.GetNetEntity(scene.TabletUid));
            var state = (KsSalvageTabletBuiState)CEntMan.GetComponent<UserInterfaceComponent>(clientTabletUid).States[KsSalvageTabletUiKey.Key];
            Assert.That(state.Tasks, Has.Count.EqualTo(taskCount), "the refused drop must be undone on screen");
        });
    }

    [Test]
    public async Task ATrackRefusedForTheTaskItselfIsAnswered()
    {
        var scene = await OpenLoggedInTabletAsync();
        var task = await FirstTasks(scene);
        await SendAndSettle(scene, new KsSalvageTabletTrackTaskMessage(task[0]));

        // Already tracked, so refused, by someone with every right to ask.
        var before = await CurrentState(scene);
        await SendAndSettle(scene, new KsSalvageTabletTrackTaskMessage(task[0]));
        Assert.That(await CurrentState(scene), Is.Not.SameAs(before), "A refused Track must send a state back.");
    }

    [Test]
    public async Task ADropRefusedForTheCooldownIsAnswered()
    {
        var scene = await OpenLoggedInTabletAsync();
        var task = await FirstTasks(scene);
        await SendAndSettle(scene, new KsSalvageTabletDropTaskMessage(task[0]));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid).NextDropTime, Is.GreaterThan(Server.Timing.CurTime),
                "precondition: the first drop started a cooldown");
        });

        var before = await CurrentState(scene);
        await SendAndSettle(scene, new KsSalvageTabletDropTaskMessage(task[1]));
        Assert.That(await CurrentState(scene), Is.Not.SameAs(before), "A refused Drop must send a state back.");
    }

    private async Task<ProtoId<KsSalvageTaskPrototype>[]> FirstTasks(OpenTablet scene)
    {
        var tasks = Array.Empty<ProtoId<KsSalvageTaskPrototype>>();
        await Server.WaitAssertion(() =>
        {
            tasks = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid).Tasks.Select(task => task.Task).ToArray();
            Assert.That(tasks, Has.Length.AtLeast(2), "precondition: the account has two tasks");
        });
        return tasks;
    }

    private async Task SendAndSettle(OpenTablet scene, BoundUserInterfaceMessage message)
    {
        await Client.WaitPost(() => SendFromClient(scene, message));
        await Pair.RunTicksSync(5);
    }

    private async Task<BoundUserInterfaceState?> CurrentState(OpenTablet scene)
    {
        BoundUserInterfaceState? state = null;
        await Server.WaitPost(() => state = ServerState(scene));
        return state;
    }

    /// <summary>
    ///     The server says whether it took an order, and the cart follows that answer: refused, it keeps what was picked;
    ///         taken, it empties.
    /// </summary>
    [Test]
    public async Task TheCartEmptiesOnlyWhenTheServerTakesTheOrder()
    {
        var scene = await OpenLoggedInTabletAsync();
        var product = CProtoMan.EnumeratePrototypes<KsSalvageProductPrototype>().Where(product => product.MinRank == 0).MinBy(product => product.Cost)!;
        ProtoId<KsSalvageProductPrototype> productId = product.ID;

        KsSalvageTabletOrderWindow OrderWindow() => OpenWindows<KsSalvageTabletOrderWindow>().Single();

        await Client.WaitPost(() =>
        {
            OpenWindows<KsSalvageTabletWindow>().Single().ShowOrders();
            OrderWindow().ChangeAmount(productId, 1);
            SendFromClient(scene, new KsSalvageTabletOrderMessage(new Dictionary<ProtoId<KsSalvageProductPrototype>, int>(OrderWindow().Cart)));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(OrderWindow().Cart.GetValueOrDefault(productId), Is.EqualTo(1), "A refused order must leave the cart as it was.");
        });

        await Server.WaitPost(() =>
        {
            var accountComponent = SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid);
            SEntMan.System<KsSalvageTabletSystem>().AddPoints((scene.CardUid, accountComponent), product.Cost);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitPost(() =>
        {
            SendFromClient(scene, new KsSalvageTabletOrderMessage(new Dictionary<ProtoId<KsSalvageProductPrototype>, int>(OrderWindow().Cart)));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(OrderWindow().Cart, Is.Empty, "A taken order must empty the cart.");
        });
    }
}
