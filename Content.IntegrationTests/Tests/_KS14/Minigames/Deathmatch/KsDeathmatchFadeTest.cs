#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames.Deathmatch;
using Content.Client._KS14.PopupLocalization;
using Content.Server._KS14.Minigames.Deathmatch;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>The end of a match for the player on the arena: the fade to black, and the winner's rainbow popup.</summary>
[TestFixture]
public sealed class KsDeathmatchFadeTest : KsDeathmatchTestBase
{
    private bool HasFade()
    {
        return Client.EntMan.System<KsDeathmatchFadeSystem>().Fade != null;
    }

    private async Task MoveOffArena(Fighter fighter, TestMapData map)
    {
        await Server.WaitPost(() => SEntMan.System<TransformSystem>().SetCoordinates(CloneOf(fighter), map.GridCoords));
        await Pair.RunTicksSync(5);
    }

    /// <summary>A quick match, run out of time, stopped while it is over but its arena is still there.</summary>
    private async Task<(TestMapData Map, List<Fighter> Fighters, Entity<KsDeathmatchComponent> Match)> Ended(bool clientLeavesFirst)
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatch(fighters, QuickArena);
        await Pair.RunTicksSync(10);

        if (clientLeavesFirst)
            await MoveOffArena(fighters[0], map);

        await RunSeconds(Server.ProtoMan.Index(QuickArena).TimeLimit.TotalSeconds + 0.5);
        await Pair.RunTicksSync(5);
        return (map, fighters, match);
    }

    [Test]
    public async Task ThePlayerOnTheArenaGetsAFadeThatIsFullWhenTheArenaCloses()
    {
        var (_, _, match) = await Ended(clientLeavesFirst: false);

        Assert.That(HasFade(), Is.True, "someone on the arena when the match ends gets the fade");
        var closeAt = LobbyOf(match).CloseAt!.Value;
        var endsAt = TimeSpan.Zero;
        await Client.WaitPost(() => endsAt = Client.EntMan.System<KsDeathmatchFadeSystem>().Fade!.EndsAt);
        Assert.That(endsAt, Is.EqualTo(closeAt), "fully black exactly when the arena is torn down");
    }

    [Test]
    public async Task ThePlayerOffTheArenaGetsNoFade()
    {
        await Ended(clientLeavesFirst: true);
        Assert.That(HasFade(), Is.False);
    }

    [Test]
    public async Task TheFadeGoesWhenThePlayerLeavesTheArena()
    {
        var (map, fighters, _) = await Ended(clientLeavesFirst: false);
        Assert.That(HasFade(), Is.True);

        await MoveOffArena(fighters[0], map);
        await Pair.RunTicksSync(5);

        Assert.That(HasFade(), Is.False, "a black screen must not outlive the arena");
    }

    private async Task<bool> WinPopupShownAfterKilling(int victim)
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatch(fighters);
        await Pair.RunTicksSync(10);

        await Kill(CloneOf(fighters[victim]));
        await Pair.RunTicksSync(15);
        return Client.EntMan.System<KsRainbowPopupSystem>().Showing;
    }

    [Test]
    public async Task TheWinnerGetsTheRainbowPopup()
    {
        Assert.That(await WinPopupShownAfterKilling(victim: 1), Is.True);
    }

    [Test]
    public async Task TheFadeCoversTheWholeWindowUnderTheWinPopup()
    {
        Assert.That(await WinPopupShownAfterKilling(victim: 1), Is.True, "the winner never got the popup");
        Assert.That(HasFade(), Is.True, "the winner on the arena never got the fade");

        // Two frames, so both systems have had their turn at keeping their control on top.
        await Pair.RunTicksSync(2);
        await Client.WaitPost(() =>
        {
            var root = Client.ResolveDependency<IUserInterfaceManager>().RootControl;
            var fade = Client.EntMan.System<KsDeathmatchFadeSystem>().Fade!;
            var popup = root.Children.OfType<KsRainbowPopupControl>().Single();

            Assert.Multiple(() =>
            {
                Assert.That(fade.Parent, Is.SameAs(root), "the fade must be over the whole window, HUD and chat too");
                Assert.That(fade.PixelSize, Is.EqualTo(root.PixelSize), "the fade must be as big as the window");
                Assert.That(popup.GetPositionInParent(), Is.GreaterThan(fade.GetPositionInParent()),
                    "the fade must not be drawn over the win popup");
                Assert.That(fade.GetPositionInParent(), Is.GreaterThan(root.ChildCount - 3),
                    "the fade must be over everything but the popup");
            });
        });
    }

    [Test]
    public async Task ALoserGetsNoRainbowPopup()
    {
        Assert.That(await WinPopupShownAfterKilling(victim: 0), Is.False);
    }

    [Test]
    public async Task TheRainbowPopupGoesWhenTheWinnerLeavesTheirBody()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatch(fighters);
        await Pair.RunTicksSync(10);

        await Kill(CloneOf(fighters[1]));
        await Pair.RunTicksSync(15);
        Assert.That(Client.EntMan.System<KsRainbowPopupSystem>().Showing, Is.True, "the winner never got the popup to lose");

        // Well inside the popup's lifetime: only the change of body can take it away.
        await Server.WaitPost(() =>
        {
            var elsewhere = SEntMan.SpawnEntity(null, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(fighters[0].Session, elsewhere);
        });
        await Pair.RunTicksSync(3);

        Assert.That(Client.EntMan.System<KsRainbowPopupSystem>().Showing, Is.False,
            "the win popup stayed over the entity the player went to");
    }
}
