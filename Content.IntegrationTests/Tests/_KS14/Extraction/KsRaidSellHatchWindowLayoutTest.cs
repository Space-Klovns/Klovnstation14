#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Fence;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The sell window laid out at its default size with long, realistic item names, under both themes and in both
///         languages: names keep readable room and end in "…" rather than mid-letter, there is a gap before the where
///         column, the columns and buttons show their text whole, the title buttons stand apart inside the section,
///         and the window is as tall as its few rows rather than its cap. The headless client measures real fonts.
/// </summary>
[TestFixture]
[TestOf(typeof(KsTguiSellHatchWindow))]
public sealed class KsRaidSellHatchWindowLayoutTest : GameTest
{
    /// <summary>
    ///     Less than the row's own separation, so it holds only if the name stops short of its edge.
    /// </summary>
    private const float MinimumNameToWhereGap = 6f;

    /// <summary>
    ///     Title buttons further apart than this read as separate in both themes.
    /// </summary>
    private const float MinimumButtonGap = 4f;

    private const float Slack = 0.5f;

    private readonly List<EntityUid> _rowItemUids = new();

    private readonly EntProtoId _rowItem = "KsTestSellHatchLayoutItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestSellHatchLayoutItem
";

    /// <summary>
    ///     Names as long as real ones get, a partial stack among them, and a container name for the where column.
    /// </summary>
    private static readonly Dictionary<string, (string[] Names, string Container)> Texts = new()
    {
        ["en-US"] = (
            ["scratched data disk", "salvaged capacitor", "battered airlock control board (3 of 5)", "dented ammunition box"],
            "operative's duffel bag"),
        ["ru-RU"] = (
            ["исцарапанный диск", "снятый конденсатор", "покорёженная плата управления шлюзом (3 из 5)", "помятая коробка патронов"],
            "вещмешок оперативника"),
    };

    [TestCase(true, "en-US")]
    [TestCase(false, "en-US")]
    [TestCase(true, "ru-RU")]
    [TestCase(false, "ru-RU")]
    public async Task LongNamesFitAtDefaultSize(bool tgui, string culture)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await OverrideCVar(Side.Client, KsCCVars.ClientLocale, culture);

        KsTguiSellHatchWindow window = default!;
        await Client.WaitPost(() =>
        {
            window = new KsTguiSellHatchWindow();
            window.OpenCentered();
            window.Update(BuildModel(culture));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Rows, Has.Count.EqualTo(Texts[culture].Names.Length), "precondition: every row is listed");
            Assert.That(window.Size.Y, Is.LessThan(KsTguiSellHatchWindow.MaxDefaultHeight - Slack),
                $"a few rows ({window.Size}) should give a short window, not one at its cap with empty space under them");
            foreach (var row in window.Rows)
            {
                AssertRowFits(row);
            }

            AssertTitleButtonsFit(window);
        });
        await Close(window);
    }

    /// <summary>
    ///     Opening never shows a frame at the default height: the window stays unseen until it has been fitted, and
    ///         from then on is drawn at the fitted size.
    /// </summary>
    [Test]
    public async Task OpeningShowsNoFrameAtTheDefaultHeight()
    {
        KsTguiSellHatchWindow window = default!;
        await Client.WaitPost(() =>
        {
            window = new KsTguiSellHatchWindow();
            window.OpenCentered();
            window.Update(BuildModel("en-US"));
        });

        var shownFrames = 0;
        for (var i = 0; i < 10; i++)
        {
            await Client.WaitRunTicks(1);
            await Client.WaitAssertion(() =>
            {
                if (window.Modulate.A <= 0f)
                {
                    Assert.That(window.Fitted, Is.False, "a fitted window is still unseen");
                    return;
                }

                shownFrames++;
                Assert.That(window.Size.Y, Is.LessThan(KsTguiSellHatchWindow.MaxDefaultHeight - Slack),
                    $"the window was shown at {window.Size} before it fitted its few rows");
            });
        }

        Assert.That(shownFrames, Is.GreaterThan(0), "the window never showed");
        await Close(window);
    }

    /// <summary>
    ///     Leaves the client as it was: the pair goes to the next test as it is.
    /// </summary>
    private async Task Close(KsTguiSellHatchWindow window)
    {
        await Client.WaitPost(() =>
        {
            window.Close();
            foreach (var uid in _rowItemUids)
            {
                CEntMan.DeleteEntity(uid);
            }

            _rowItemUids.Clear();
        });
    }

    private KsTguiSellHatchModel BuildModel(string culture)
    {
        var localization = Client.ResolveDependency<ILocalizationManager>();
        var (names, container) = Texts[culture];
        var rows = new List<KsTguiSellHatchRowModel>();
        EntityUid? bagUid = null;
        for (var i = 0; i < names.Length; i++)
        {
            var uid = CEntMan.SpawnEntity(_rowItem, MapCoordinates.Nullspace);
            _rowItemUids.Add(uid);
            var inBag = i == names.Length - 1 && bagUid != null;
            var where = inBag
                ? localization.GetString("ks-tgui-fence-hatch-where-in", ("container", container))
                : localization.GetString("ks-tgui-fence-hatch-where-hands");
            var scrip = (int) Math.Pow(10, i + 1) + 5;
            rows.Add(new KsTguiSellHatchRowModel(uid, inBag ? bagUid : null, inBag ? 1 : 0, names[i], where,
                inBag ? names[i - 1] : null, scrip * 2, scrip, false));
            bagUid = uid;
        }

        return new KsTguiSellHatchModel(rows, 18, 0.5f, 7);
    }

    private static void AssertRowFits(KsTguiSellHatchRow row)
    {
        var name = row.NameLabel;
        var where = row.WhereLabel;
        var price = row.PriceLabel;
        var context = $"row '{row.NameText}'";

        Assert.That(name.Size.X, Is.GreaterThanOrEqualTo(KsTguiSellHatchWindow.MinimumNameWidth - Slack),
            $"{context}: the name has too little room to read");
        var shownNameWidth = name.TextWidth(name.Text ?? string.Empty);
        Assert.That(shownNameWidth, Is.LessThanOrEqualTo(name.Size.X + Slack),
            $"{context}: the name runs past its label, cut mid-letter instead of ending in an ellipsis");
        Assert.That(where.Position.X - (name.Position.X + shownNameWidth), Is.GreaterThanOrEqualTo(MinimumNameToWhereGap),
            $"{context}: the name runs into the where column");

        Assert.That(where.Size.X, Is.GreaterThan(0f), $"{context}: the where column has no room");
        Assert.That(where.TextWidth(where.Text ?? string.Empty), Is.LessThanOrEqualTo(where.Size.X + Slack),
            $"{context}: the where text runs past its column");
        Assert.That(price.FullTextWidth, Is.LessThanOrEqualTo(price.Size.X + Slack), $"{context}: the price is cut");
        Assert.That(price.IsCut, Is.False, $"{context}: the price is cut");
        Assert.That(price.Position.X, Is.GreaterThanOrEqualTo(where.Position.X + where.Size.X), $"{context}: price overlaps where");

        var sell = row.SellButton;
        sell.Measure(Vector2Helpers.Infinity);
        Assert.That(sell.DesiredSize.X, Is.LessThanOrEqualTo(sell.Size.X + Slack), $"{context}: the Sell button is squeezed");
        Assert.That(sell.GlobalPosition.X, Is.GreaterThanOrEqualTo(price.GlobalPosition.X + price.Size.X),
            $"{context}: the Sell button overlaps the price");

        Assert.That(row.Parent, Is.Not.Null);
        Assert.That(row.Position.X + row.Size.X, Is.LessThanOrEqualTo(row.Parent!.Size.X + Slack),
            $"{context}: the row is wider than the list");
    }

    private static void AssertTitleButtonsFit(KsTguiSellHatchWindow window)
    {
        Assert.That(window.ListSection.TitleShortfall, Is.LessThanOrEqualTo(Slack),
            "the list's title and its buttons don't fit side by side");

        KsTguiButton[] buttons = [window.SelectAllButton, window.SellSelectedButton];
        for (var i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            var fullText = button.FullText ?? string.Empty;
            Assert.That(button.TextWidth(fullText), Is.LessThanOrEqualTo(button.Label.Size.X + Slack),
                $"title button '{fullText}' is cut short");
            if (i == 0)
                continue;

            var previous = buttons[i - 1];
            Assert.That(button.GlobalPosition.X - (previous.GlobalPosition.X + previous.Size.X), Is.GreaterThanOrEqualTo(MinimumButtonGap),
                $"title buttons '{previous.FullText}' and '{fullText}' touch or overlap");
        }

        var section = window.ListSection;
        var last = buttons[^1];
        Assert.That(last.GlobalPosition.X + last.Size.X, Is.LessThanOrEqualTo(section.GlobalPosition.X + section.Size.X + Slack),
            "the title buttons run past the section");
        Assert.That(buttons[0].GlobalPosition.X, Is.GreaterThanOrEqualTo(section.GlobalPosition.X),
            "the title buttons run past the section's left edge");
    }
}
