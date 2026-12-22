#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames;
using Content.Client._KS14.Minigames.UI;
using Content.Client.Lobby;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>
///     The lobby window's preview of the viewer's own character: the species the minigame's copy rules give them, wearing
///         the preview gear of their choice, each choice in turn while it is random, and nothing once no choice has gear.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMinigameCharacterPreview))]
public sealed class KsMinigameCharacterPreviewTest : KsMinigameTestBase
{
    private const string CharacterName = "Skree Skree";

    // The test minigame replaces Vox with Human.
    private readonly ProtoId<SpeciesPrototype> _replaced = "Vox";
    private readonly ProtoId<SpeciesPrototype> _fallback = "Human";

    [Test]
    public async Task ThePreviewIsTheCopyInTheChosenGearAndCyclesWhileRandom()
    {
        await GhostSessions(1);
        await Client.WaitPost(() =>
        {
            var preferences = Client.ResolveDependency<IClientPreferencesManager>();
            var profile = HumanoidCharacterProfile.RandomWithSpecies(_replaced).WithName(CharacterName);
            preferences.UpdateCharacter(profile, preferences.Preferences!.SelectedCharacterIndex);
            Client.System<KsMinigamesSystem>().RequestOpen();
        });
        await Server.WaitPost(() =>
        {
            CreateLobby(Pair.Player!);
            Assert.That(Lobbies.SetChoice(Pair.Player!, KsTestMinigameSystem.KitOption, "k1"), Is.Null);
        });
        await Pair.RunTicksSync(10);

        var window = FindWindow();
        await Client.WaitAssertion(() =>
        {
            var preview = window.LobbyView.Preview;
            Assert.That(preview.Visible, Is.True, "a player option with preview gear shows the preview");
            Assert.That(preview.ShownChoice?.Value, Is.EqualTo("k1"));
            AssertDummy(preview, _fallback, TestSystem.KitGearA);
        });

        // Random: the first choice with gear, then the next.
        await Server.WaitPost(() => Assert.That(Lobbies.SetChoice(Pair.Player!, KsTestMinigameSystem.KitOption, null), Is.Null));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var preview = window.LobbyView.Preview;
            Assert.That(preview.ShownChoice?.Value, Is.EqualTo("k1"));
            AssertDummy(preview, _fallback, TestSystem.KitGearA);

            preview.AdvanceCycle();
            Assert.That(preview.ShownChoice?.Value, Is.EqualTo("k2"), "random moves on to the next choice");
            AssertDummy(preview, _fallback, TestSystem.KitGearB);
        });

        // Mode b offers only k3, which has no gear: no preview, and its dummy is gone.
        EntityUid shown = default;
        await Client.WaitPost(() => shown = window.LobbyView.Preview.Dummy);
        await Server.WaitPost(() => Assert.That(Lobbies.SetSetting(Pair.Player!, KsTestMinigameSystem.ModeOption, "b"), Is.Null));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.LobbyView.Preview.Visible, Is.False);
            Assert.That(Client.EntMan.EntityExists(shown), Is.False, "a hidden preview deletes its dummy");
        });

        // Closing the window deletes the dummy too.
        await Server.WaitPost(() => Assert.That(Lobbies.SetSetting(Pair.Player!, KsTestMinigameSystem.ModeOption, "a"), Is.Null));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            shown = window.LobbyView.Preview.Dummy;
            Assert.That(Client.EntMan.EntityExists(shown), Is.True);
            window.Close();
            Assert.That(Client.EntMan.EntityExists(shown), Is.False, "closing the window deletes the dummy");
        });
    }

    private void AssertDummy(KsMinigameCharacterPreview preview, ProtoId<SpeciesPrototype> species, ProtoId<StartingGearPrototype> gear)
    {
        var dummy = preview.Dummy;
        var meta = Client.EntMan.GetComponent<MetaDataComponent>(dummy);
        Assert.That(meta.EntityPrototype?.ID, Is.EqualTo(Client.ProtoMan.Index(species).DollPrototype.Id),
            "the dummy is the species the copy rules give the character");
        Assert.That(meta.EntityName, Is.EqualTo(CharacterName), "the character's name is kept");

        var expected = Client.ProtoMan.Index(gear).Equipment.Values.Single();
        var inventory = Client.EntMan.System<InventorySystem>();
        Assert.That(inventory.TryGetSlotEntity(dummy, "pocket1", out var item), Is.True, "the choice's gear is worn");
        Assert.That(Client.EntMan.GetComponent<MetaDataComponent>(item!.Value).EntityPrototype?.ID, Is.EqualTo(expected.Id));
    }

    private KsMinigamesWindow FindWindow()
    {
        var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsMinigamesWindow>().FirstOrDefault();
        Assert.That(window, Is.Not.Null, "the open request should have opened the window");
        return window!;
    }
}
