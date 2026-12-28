#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.Client.UserInterface.Systems.MenuBar.Widgets;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared.CCVar;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Where the exfil panel goes: beside the chat, or beside the sidebar the chat is in, level with the top of it, and
///         over nothing else on the screen.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilHudControl))]
public sealed class KsRaidExfilHudPlacementTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>
    ///     The panel on the real screen of each layout, shown because the player stands on a raid map.
    /// </summary>
    [TestCase(nameof(ScreenType.Default))]
    [TestCase(nameof(ScreenType.Separated))]
    public async Task SitsBesideTheChatClearOfTheRest(string layout)
    {
        var testMap = await Pair.CreateTestMap();
        await OverrideCVar(Side.Client, CCVars.UILayout, layout);
        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<KsRaidMapComponent>(testMap.MapUid);
            var bodyUid = SEntMan.SpawnEntity(null, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, bodyUid);
        });

        // The test player has a body but no round, so the client isn't sent to the game screen by itself.
        await Client.WaitPost(() => Client.ResolveDependency<IStateManager>().RequestStateChange<GameplayState>());

        KsRaidExfilHudControl? panel = null;
        for (var i = 0; i < 500 && panel is not { Visible: true }; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => panel = FindPanel());
        }

        await Client.WaitAssertion(() =>
            Assert.That(panel?.Size.X, Is.GreaterThan(0f), "the first frame it shows in has it laid out"));

        // The panel opens, and the layout settles.
        await Pair.RunTicksSync(20);

        await Client.WaitAssertion(() =>
        {
            var screen = (InGameScreen)Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            Assert.That(panel, Is.Not.Null, "the screen has a panel");
            Assert.That(panel!.Visible, Is.True, "precondition: the panel shows on a raid map");

            var panelRect = panel.GlobalRect;
            var topBar = screen.GetWidget<GameTopMenuBar>()!;
            var chat = screen.ChatBox;
            var report = $"screen {screen.Size}, panel {panelRect}, chat {chat.GlobalRect}, top bar {topBar.GlobalRect}";

            Assert.That(Overlaps(panelRect, topBar.GlobalRect), Is.False, $"clear of the menu buttons: {report}");
            Assert.That(Overlaps(panelRect, chat.GlobalRect), Is.False, $"clear of the chat: {report}");
            Assert.That(Overlaps(panelRect, screen.GetWidget<ActionsBar>()!.ActionsContainer.GlobalRect), Is.False, $"clear of the actions: {report}");
            Assert.That(panelRect.Left, Is.GreaterThanOrEqualTo(0f), $"on the screen: {report}");

            var expectedTop = layout == nameof(ScreenType.Separated) ? topBar.GlobalPosition.Y : chat.GlobalPosition.Y;
            Assert.That(panelRect.Right, Is.InRange(chat.GlobalPosition.X - 40f, chat.GlobalPosition.X), $"next to the chat: {report}");
            Assert.That(panelRect.Top, Is.EqualTo(expectedTop).Within(1f), $"level with the top of the chat, or of its sidebar: {report}");
        });
    }

    /// <summary>
    ///     With room, the panel is level with the chat; without, it is below what has the left of the screen; and it goes back up
    ///         when there is room again.
    /// </summary>
    [Test]
    public async Task GoesBelowWhatItHasNoRoomBeside()
    {
        LayoutContainer parent = default!;
        Control chat = default!;
        Control topBar = default!;
        KsRaidExfilHudControl panel = default!;

        async Task PlaceWithChatAt(float chatLeft)
        {
            await Client.WaitPost(() => LayoutContainer.SetPosition(chat, new Vector2(chatLeft, 10f)));
            await Pair.RunTicksSync(5);
            await Client.WaitPost(() => panel.Place(chat, chat, topBar));
            await Pair.RunTicksSync(5);
        }

        await Client.WaitPost(() =>
        {
            parent = new LayoutContainer { SetSize = new Vector2(1200f, 700f) };
            chat = new Control { SetSize = new Vector2(100f, 100f) };
            topBar = new Control { SetSize = new Vector2(300f, 64f) };
            panel = new KsRaidExfilHudControl { Visible = true };
            parent.AddChild(chat);
            parent.AddChild(topBar);
            parent.AddChild(panel);
            Client.ResolveDependency<IUserInterfaceManager>().StateRoot.AddChild(parent);
        });

        await PlaceWithChatAt(1000f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.Position.Y, Is.EqualTo(10f).Within(1f), "room beside the bar: level with the chat");
            Assert.That(panel.Position.X + panel.Size.X, Is.InRange(980f, 1000f), "next to the chat");
        });

        // Folded it would fit here, but not opened, and it doesn't move as it opens.
        await PlaceWithChatAt(topBar.Size.X + 200f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.Position.X, Is.GreaterThan(topBar.Position.X + topBar.Size.X), "precondition: the folded panel is short enough for the room");
            Assert.That(panel.Position.Y, Is.GreaterThanOrEqualTo(topBar.Position.Y + topBar.Size.Y), "no room to open: below the bar");
        });

        await PlaceWithChatAt(500f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.Position.Y, Is.GreaterThanOrEqualTo(topBar.Position.Y + topBar.Size.Y), "no room: below the bar");
            Assert.That(panel.Position.X + panel.Size.X, Is.InRange(480f, 500f), "still next to the chat");
        });

        // What opens below the bar pushes it on down.
        var vote = default(Control)!;
        await Client.WaitPost(() =>
        {
            vote = new Control { SetSize = new Vector2(300f, 120f) };
            parent.AddChild(vote);
            LayoutContainer.SetPosition(vote, new Vector2(0f, 74f));
        });
        await Pair.RunTicksSync(5);
        await Client.WaitPost(() => panel.Place(chat, chat, topBar, clearOfNext: vote));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(panel.Position.Y, Is.GreaterThanOrEqualTo(194f), "a vote below the bar: below that"));

        await PlaceWithChatAt(1000f);
        await Client.WaitAssertion(() => Assert.That(panel.Position.Y, Is.EqualTo(10f).Within(1f), "room again: back up"));

        await Client.WaitPost(() => parent.Orphan());
    }

    private KsRaidExfilHudControl? FindPanel()
    {
        return Descendants(Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen).OfType<KsRaidExfilHudControl>().FirstOrDefault();
    }

    private static bool Overlaps(UIBox2 a, UIBox2 b)
    {
        return a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
    }

    private static IEnumerable<Control> Descendants(Control? control)
    {
        return control == null ? [] : control.Children.SelectMany(child => Descendants(child).Prepend(child));
    }
}
