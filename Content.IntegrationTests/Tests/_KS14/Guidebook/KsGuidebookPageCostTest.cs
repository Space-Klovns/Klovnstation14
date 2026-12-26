#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client.Guidebook;
using Content.Client.Guidebook.Controls;
using Content.Client.Guidebook.Richtext;
using Content.Client.UserInterface.ControlExtensions;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Guidebook;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Guidebook;

/// <summary>
///     A guidebook page builds all of its controls at once, and the engine styles only so many in a frame. Past that the
///         rest of the page shows unstyled for a frame, after a frame spent on nothing else.
/// </summary>
[TestOf(typeof(GuideReagentEmbed))]
public sealed class KsGuidebookPageCostTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    /// <summary>
    ///     A page shares its frame with the rest of the interface and grows with the content, so it gets half.
    /// </summary>
    private const float AllowedShareOfLimit = 0.5f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestPageFeed
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reagent
  id: KsTestPageMade
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reaction
  id: KsTestPageReaction
  minTemp: 321.5
  reactants:
    KsTestPageFeed:
      amount: 1
  products:
    KsTestPageMade: 1
";

    private static readonly ProtoId<GuideEntryPrototype> ChemicalsPage = "Chemicals";

    private readonly ProtoId<ReagentPrototype> _madeReagent = "KsTestPageMade";
    private const string ReactionTemperature = "321.5";

    [Test]
    public async Task EveryPageStaysWellUnderTheStyleLimit()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var parser = client.ResolveDependency<DocumentParsingManager>();
            var resourceManager = client.ResolveDependency<IResourceManager>();
            var allowed = StyleLimit(client.ResolveDependency<IUserInterfaceManager>()) * AllowedShareOfLimit;

            using (Assert.EnterMultipleScope())
            {
                foreach (var page in client.ProtoMan.EnumeratePrototypes<GuideEntryPrototype>())
                {
                    using var reader = resourceManager.ContentFileReadText(page.Text);
                    var document = new Document();
                    Assert.That(parser.TryAddMarkup(document, reader.ReadToEnd()), page.ID);

                    var count = Descendants(document).Count();
                    TestContext.Out.WriteLine($"{page.ID}: {count} controls");
                    Assert.That(count, Is.LessThan(allowed), $"The {page.ID} page builds too many controls at once.");

                    // What is closed isn't built yet, so a page parses even if one of its recipes can't be shown.
                    Assert.That(() => OpenSections(document), Throws.Nothing, $"A closed section of the {page.ID} page can't be built.");
                    document.Dispose();
                }
            }
        });
    }

    [Test]
    public async Task ASearchFindsWhatAClosedSectionHolds()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var closed = new GuideReagentEmbed(client.ProtoMan.Index(_madeReagent));
            var opened = new GuideReagentEmbed(client.ProtoMan.Index(_madeReagent));
            OpenSections(opened);

            var texts = opened.GetControlOfType<RichTextLabel>().Select(label => label.GetMessage())
                .Concat(opened.GetControlOfType<Label>().Select(label => label.Text))
                .Where(text => !string.IsNullOrEmpty(text))
                .ToList();

            Assert.That(texts, Has.Some.Contains(ReactionTemperature), "The open recipe doesn't show its temperature, so this proves nothing.");
            Assert.That(closed.ChildrenContainText(ReactionTemperature), Is.False, "The closed recipe is already built.");

            using (Assert.EnterMultipleScope())
            {
                foreach (var text in texts)
                {
                    Assert.That(closed.CheckMatchesSearch(text!), $"A closed card isn't found by \"{text}\", which it shows when open.");
                }

                Assert.That(opened.CheckMatchesSearch(ReactionTemperature), "An open card isn't found by its recipe.");
                Assert.That(closed.CheckMatchesSearch("ks no reagent says this"), Is.False, "A card is found by text it doesn't have.");
            }

            // Neither having been searched nor being opened again builds a section twice.
            OpenSections(closed);
            foreach (var body in Descendants(closed).OfType<CollapsibleBody>().ToList())
            {
                body.Visible = false;
            }
            OpenSections(closed);
            Assert.That(Descendants(closed).Count(), Is.EqualTo(Descendants(opened).Count()), "A section was built more than once.");

            closed.Dispose();
            opened.Dispose();
        });
    }

    [Test]
    public async Task LinksInASectionOpenedLaterWork()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var window = new GuidebookWindow();
            window.OpenCentered();
            window.UpdateGuides(new Dictionary<ProtoId<GuideEntryPrototype>, GuideEntry>
            {
                [ChemicalsPage] = client.ProtoMan.Index(ChemicalsPage),
            });

            var cards = Descendants(window).OfType<GuideReagentEmbed>().ToList();
            var onPage = cards.Select(card => card.RepresentedPrototype).ToHashSet();

            // The first card whose recipe links to another card.
            GuidebookRichPrototypeLink? link = null;
            foreach (var card in cards)
            {
                OpenSections(card);
                link = Descendants(card).OfType<GuidebookRichPrototypeLink>()
                    .FirstOrDefault(candidate => candidate.LinkedPrototype != null && onPage.Contains(candidate.LinkedPrototype));
                if (link != null)
                    break;
            }

            Assert.That(link, Is.Not.Null, "No recipe on the page links to another card.");
            Assert.That(link!.DefaultCursorShape, Is.EqualTo(Control.CursorShape.Hand), "A link in a section opened later can't be clicked.");

            window.Close();
            window.Dispose();
        });
    }

    /// <summary>
    ///     As a click on every heading does. A collapsible only listens to its heading once drawn, which nothing is here.
    /// </summary>
    private static void OpenSections(Control parent)
    {
        foreach (var body in Descendants(parent).OfType<CollapsibleBody>().ToList())
        {
            body.Visible = true;
        }
    }

    private static int StyleLimit(IUserInterfaceManager userInterfaceManager)
    {
        // Public on an internal class.
        var field = userInterfaceManager.GetType().GetField("ControlUpdateLimit", BindingFlags.Public | BindingFlags.Static);
        Assert.That(field, Is.Not.Null, "The engine's limit on control updates has moved.");
        return (int)field!.GetRawConstantValue()!;
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (var child in parent.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
