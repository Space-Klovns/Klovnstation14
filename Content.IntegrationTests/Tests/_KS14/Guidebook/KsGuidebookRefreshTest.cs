#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client.Guidebook.Controls;
using Content.Client.UserInterface.ControlExtensions;
using Content.Client.UserInterface.Systems.Guidebook;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CCVar;
using Content.Shared.Guidebook;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Guidebook;

/// <summary>
///     An open guidebook follows a change of language, or of the prototypes it shows, without being opened again.
/// </summary>
[TestOf(typeof(GuidebookUIController))]
public sealed class KsGuidebookRefreshTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        Connected = true,
        DummyTicker = false,
        InLobby = false,
        Destructive = true, // one test changes the client's prototypes
    };

    /// <summary>
    ///     Its page has a translation, headed by this title as the contents are.
    /// </summary>
    private static readonly ProtoId<GuideEntryPrototype> TranslatedPage = "ChemicalFires";

    private const string TranslatedTitle = "guide-entry-chemical-fires";
    private const string OtherTitle = "guide-entry-fires";

    [Test]
    public async Task AnOpenPageFollowsTheLanguage()
    {
        await OpenGuidebook();
        var englishTitle = await Localized(TranslatedTitle);
        await AssertShown(englishTitle);

        await Client.WaitPost(() =>
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, "ru-RU"));
        await Pair.RunTicksSync(2);

        var russianTitle = await Localized(TranslatedTitle);
        Assert.That(russianTitle, Is.Not.EqualTo(englishTitle), "precondition: the title is translated");
        await AssertShown(russianTitle);
    }

    [Test]
    public async Task TheContentsFollowAPrototypeReload()
    {
        await OpenGuidebook();

        await Client.WaitPost(() =>
        {
            var changed = new Dictionary<Type, HashSet<string>>();
            CProtoMan.LoadString($@"
- type: guideEntry
  id: {TranslatedPage}
  name: {OtherTitle}
  text: {CProtoMan.Index(TranslatedPage).Text}
", overwrite: true, changed);
            CProtoMan.ReloadPrototypes(changed);
        });
        await Pair.RunTicksSync(2);

        var newTitle = await Localized(OtherTitle);
        await Client.WaitAssertion(() =>
        {
            Assert.That(SelectedTitle(), Is.EqualTo(newTitle));
        });
    }

    private async Task OpenGuidebook()
    {
        await Client.WaitPost(() => GuidebookController.OpenGuidebook(selected: TranslatedPage));
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() => Assert.That(Window.IsOpen, Is.True, "precondition: the guidebook opened"));
    }

    private async Task AssertShown(string title)
    {
        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SelectedTitle(), Is.EqualTo(title), "the contents are in another language");
                Assert.That(Window.FindControl<Control>("EntryContainer").ChildrenContainText(title), Is.True, "the page is in another language");
            }
        });
    }

    private async Task<string> Localized(string key)
    {
        var text = string.Empty;
        await Client.WaitPost(() => text = Client.ResolveDependency<ILocalizationManager>().GetString(key));
        return text;
    }

    private string? SelectedTitle() => Window.Tree.SelectedItem?.Label.Text;

    private GuidebookUIController GuidebookController =>
        Client.Resolve<IUserInterfaceManager>().GetUIController<GuidebookUIController>();

    private GuidebookWindow Window =>
        Client.Resolve<IUserInterfaceManager>().WindowRoot.Children.OfType<GuidebookWindow>().Single();
}
