using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Robust.Shared.Maths;
using static Content.IntegrationTests.Tests._KS14.UserInterface.KsControlTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The colours the theme works out, which needs no client.
/// </summary>
[TestOf(typeof(KsTguiColors))]
public sealed class KsTguiColorPureTest
{
    /// <summary>
    ///     What <c>themes/admin.scss</c> sets, taken through the same derivations as every other theme: base
    ///         <c>hsl(205, 17%, 20%)</c>, <c>--primary-hue: 200</c> (saturation and lightness stay tgui's), a title bar with
    ///         <c>--secondary-saturation: 0</c> and a 1.75 lightness adjustment, a gradient spread of 6, and both stripes set.
    /// </summary>
    [Test]
    public void AdminPaletteComesOutOfItsTokens()
    {
        var admin = KsTguiThemePalette.Admin;

        Assert.Multiple(() =>
        {
            AssertColor(admin.Base, KsTguiColors.FromHsl(205f, 17f, 20f), "base");
            // --secondary-saturation 0 takes the colour out of the title bar, and the adjustment is 1.75 over the base's 20.
            AssertColor(admin.TitleBar, KsTguiColors.FromHsl(205f, 0f, 21.75f), "title bar");
            AssertColor(admin.BaseStart, KsTguiColors.FromHsl(205f, 17f, 26f), "gradient start");
            AssertColor(admin.BaseEnd, KsTguiColors.FromHsl(205f, 17f, 14f), "gradient end");
            AssertColor(admin.PrimaryBase, KsTguiColors.FromHsl(200f, 37.5f, 45f), "primary keeps tgui's saturation and lightness");
            AssertColor(admin.Primary.Element, KsTguiColors.FromHsl(200f, 37.5f, 40f), "button");
            AssertColor(admin.Label, KsTguiColors.FromHsl(200f, 17.5f, 62.5f), "label follows the primary's hue");
            AssertColor(admin.InputBackground, KsTguiColors.FromHsl(205f, 17f, 5f), "input follows the base");
            AssertColor(admin.InputBorder, KsTguiColors.FromHsl(200f, 100f, 75f), "input border follows the primary's hue");
            // Nothing else is set, so a selected button, caution and danger are tgui's own.
            AssertColor(admin.SelectedButton.Element, KsTguiThemePalette.Nanotrasen.SelectedButton.Element, "selected");
            AssertColor(admin.Danger.Element, KsTguiThemePalette.Nanotrasen.Danger.Element, "danger");
            Assert.That(admin.LogoTexture, Is.EqualTo("admin_logo.png"));
        });
    }

    /// <summary>
    ///     Both stripes are set by the admin theme and only the odd one by the others, so the clear even stripe is how a
    ///         theme without one stays as it was.
    /// </summary>
    [Test]
    public void AdminHasBothStripesAndTheOthersOnlyTheOdd()
    {
        Assert.Multiple(() =>
        {
            Assert.That(KsTguiThemePalette.Admin.Candystripe.A, Is.GreaterThan(0f));
            Assert.That(KsTguiThemePalette.Admin.CandystripeEven.A, Is.GreaterThan(0f));
            Assert.That(KsTguiThemePalette.Admin.CandystripeEven, Is.Not.EqualTo(KsTguiThemePalette.Admin.Candystripe));
            Assert.That(KsTguiThemePalette.Nanotrasen.CandystripeEven.A, Is.EqualTo(0f));
            Assert.That(KsTguiThemePalette.Syndicate.CandystripeEven.A, Is.EqualTo(0f));
        });
    }

    [Test]
    public void CautionTextIsWhiteAndOnlyYellowAndWhiteAreBlack()
    {
        Assert.That(KsTguiColors.Text(KsTguiColor.Caution), Is.EqualTo(Color.White), "tgui's caution is not a low-contrast colour");
        Assert.That(KsTguiColors.Text(KsTguiColor.Yellow), Is.EqualTo(Color.Black));
        Assert.That(KsTguiColors.Text(KsTguiColor.White), Is.EqualTo(Color.Black));
    }

    [Test]
    public void ColourShadesMatchTguiCore()
    {
        // The green tgui draws as a selected button, and the primary blue behind a default one.
        AssertColor(KsTguiColors.Element(KsTguiColor.Green), Color.FromHex("#1B9844"), "#1B9844", within: 1.5f / 255f);
        AssertColor(KsTguiColors.Hovered(KsTguiColor.Green), Color.FromHex("#22C358"), "#22C358", within: 1.5f / 255f);
        AssertColor(KsTguiColors.Element(KsTguiColor.Default), Color.FromHex("#40668C"), "#40668C", within: 1.5f / 255f);
        AssertColor(KsTguiColors.Hovered(KsTguiColor.Default), Color.FromHex("#507FAF"), "#507FAF", within: 1.5f / 255f);
    }

    [TestCase(0.5f, 0.1f, 0.6f)]
    [TestCase(0.95f, 0.1f, 1f)]
    public void LightnessShiftsByPoints(float lightness, float shift, float expected)
    {
        var color = Color.FromHsl(new Vector4(0.5f, 0.5f, lightness, 1f));

        var shifted = Color.ToHsl(KsTguiFeelUIController.ShiftLightness(color, shift));

        Assert.That(shifted.Z, Is.EqualTo(expected).Within(0.01f), "the shifted lightness");
    }

    [Test]
    public void TranslucentWashesAreNotShifted()
    {
        var wash = KsTguiPalettes.Wash.WithAlpha(0.25f);

        Assert.That(KsTguiFeelUIController.ShiftLightness(wash, 0.1f), Is.EqualTo(wash), "a translucent colour is left alone");
    }

    /// <summary>
    ///     The Nanotrasen palette is worked out, not typed in, and has to land on the values that were read off tg for that
    ///         theme. If a derivation is wrong, this is where it shows, and Syndicate and Wizard take the same code.
    /// </summary>
    [Test]
    public void TheDefaultPaletteMatchesTheHandWrittenOne()
    {
        var palette = KsTguiThemePalette.Nanotrasen;

        Assert.Multiple(() =>
        {
            AssertColor(palette.Base, KsTguiPalettes.Base, "base");
            AssertColor(palette.TitleBar, KsTguiPalettes.TitleBar, "title bar (secondary)");
            AssertColor(palette.BaseStart, Color.FromHex("#2B2B2B"), "gradient start");
            AssertColor(palette.BaseEnd, Color.FromHex("#212121"), "gradient end");
            AssertColor(palette.Label, KsTguiPalettes.Label, "label");
            AssertColor(palette.PrimaryBase, KsTguiPalettes.PrimaryBase, "primary");
            AssertColor(palette.Primary.Element, KsTguiPalettes.PrimaryElement, "button");
            AssertColor(palette.Primary.Hovered, KsTguiPalettes.Primary.HoveredElement, "button hovered");
            AssertColor(palette.Primary.Pressed, KsTguiPalettes.Primary.PressedElement, "button pressed");
            AssertColor(palette.Primary.Disabled, KsTguiPalettes.Primary.DisabledElement, "button disabled");
            AssertColor(palette.SelectedButton.Element, KsTguiPalettes.SelectedElement, "selected");
            AssertColor(palette.SelectedButton.Hovered, KsTguiPalettes.SelectedHovered, "selected hovered");
            AssertColor(palette.SelectedButton.Pressed, KsTguiPalettes.Positive.PressedElement, "selected pressed");
            AssertColor(palette.SelectedButton.Disabled, KsTguiPalettes.Positive.DisabledElement, "selected disabled");
            AssertColor(palette.InputBorder, KsTguiPalettes.InputBorder, "input border");
            AssertColor(palette.InputBorderIdle, Color.FromHex("#6392C2"), "input border at rest");
            AssertColor(palette.InputBackground, Color.FromHex("#0D0D0D"), "input");
            AssertColor(palette.TabSelectedText, Color.FromHex("#DCE6EF"), "selected tab", within: 0.02f);
            AssertColor(palette.ScrollThumb, Color.FromHex("#3E3E3E"), "scrollbar");
            AssertColor(palette.TextDim, KsTguiPalettes.TextDim, "dim text");
            AssertColor(palette.TextTitle, KsTguiPalettes.TextTitle, "title text");
            AssertColor(palette.SecondaryPalette.DisabledElement, KsTguiPalettes.Secondary.DisabledElement, "secondary disabled");
            AssertColor(palette.Notice, KsTguiPalettes.Notice, "notice box");
            AssertColor(palette.Caution.Element, KsTguiColors.Element(KsTguiColor.Caution), "caution");
            AssertColor(palette.Danger.Element, KsTguiColors.Element(KsTguiColor.Danger), "danger");
        });
    }

    /// <summary>
    ///     The NoticeBox's oklch step, checked on the other four of tgui's notice colours as well, which the sheet has by hand.
    /// </summary>
    [Test]
    public void OklchStepMatchesTheHandWrittenNoticeColours()
    {
        Assert.Multiple(() =>
        {
            AssertColor(KsTguiThemePalette.OklchScale(KsTguiColors.FromHsl(210f, 65f, 47.5f), 0.825f, 0.75f), KsTguiPalettes.NoticeInfo, "blue");
            AssertColor(KsTguiThemePalette.OklchScale(KsTguiColors.FromHsl(140f, 70f, 40f), 0.825f, 0.75f), KsTguiPalettes.NoticeGood, "green");
            AssertColor(KsTguiThemePalette.OklchScale(KsTguiColors.FromHsl(0f, 70f, 50f), 0.825f, 0.75f), KsTguiPalettes.NoticeBad, "red");
            AssertColor(KsTguiThemePalette.OklchScale(KsTguiColors.FromHsl(25f, 90f, 50f), 0.825f, 0.75f), Color.FromHex("#B6571F"), "orange");
        });
    }

    /// <summary>
    ///     What <c>themes/syndicate.scss</c> and <c>wizard.scss</c> set, taken through the derivations: the values that would be
    ///         wrong first if one were mistyped.
    /// </summary>
    [Test]
    public void TheThemesComeOutOfTheirTokens()
    {
        var syndicate = KsTguiThemePalette.Syndicate;
        var wizard = KsTguiThemePalette.Wizard;

        Assert.Multiple(() =>
        {
            AssertColor(syndicate.Base, KsTguiColors.FromHsl(0f, 96f, 17f), "syndicate base");
            // --secondary-lightness-adjustment 11.5 puts the title bar at lightness 28.5.
            AssertColor(syndicate.TitleBar, KsTguiColors.FromHsl(0f, 96f, 28.5f), "syndicate title bar");
            // --base-gradient-spread 6.
            AssertColor(syndicate.BaseStart, KsTguiColors.FromHsl(0f, 96f, 23f), "syndicate gradient start");
            AssertColor(syndicate.BaseEnd, KsTguiColors.FromHsl(0f, 96f, 11f), "syndicate gradient end");
            AssertColor(syndicate.Primary.Element, KsTguiColors.FromHsl(120f, 34f, 30f), "syndicate button");
            AssertColor(syndicate.SelectedButton.Element, KsTguiColors.FromHsl(0f, 90f, 32.5f), "syndicate selected");
            AssertColor(syndicate.Label, KsTguiColors.FromHsl(120f, 17.5f, 62.5f), "syndicate label follows the primary's hue");
            AssertColor(syndicate.InputBackground, KsTguiColors.FromHsl(0f, 96f, 5f), "syndicate input follows the base's hue");
            Assert.That(syndicate.ProgressBarBackdrop.A, Is.GreaterThan(0f));

            AssertColor(wizard.Base, KsTguiColors.FromHsl(205f, 40f, 20f), "wizard base");
            // --color-secondary is set outright, so the adjustment doesn't apply.
            AssertColor(wizard.TitleBar, KsTguiColors.FromHsl(134f, 71f, 31f), "wizard title bar");
            AssertColor(wizard.InputBorder, KsTguiColors.FromHsl(225f, 25f, 40f), "wizard input border");
            AssertColor(wizard.InputBorderIdle, wizard.InputBorder, "wizard input border at rest has no alpha to flatten");
            AssertColor(wizard.Tooltip, KsTguiColors.FromHsl(134f, 61f, 42f), "wizard tooltip");
            Assert.That(wizard.Tooltip.A, Is.EqualTo(1f), "--tooltip-background is set without the .85");
            Assert.That(KsTguiThemePalette.Nanotrasen.Tooltip.A, Is.LessThan(1f));
        });
    }
}
