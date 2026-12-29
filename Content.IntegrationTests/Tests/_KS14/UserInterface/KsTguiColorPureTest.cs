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
}
