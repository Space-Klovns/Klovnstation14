#nullable enable
using System.Globalization;
using Content.Client._KS14.Guidebook.Controls;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     The guidebook's phase calculator, without a client.
/// </summary>
[TestFixture]
[TestOf(typeof(KsGuidePhaseCalculatorEmbed))]
public sealed class KsGuidePhaseCalculatorTest
{
    /// <summary>
    ///     The calculator reads numbers as a player types them: a comma is a decimal point in Russian and groups thousands in
    ///         English, and with both, the last one is the decimal point.
    /// </summary>
    [TestCase("101.325", "en-US", 101.325f)]
    [TestCase("7,400", "en-US", 7400f)]
    [TestCase("7,400.5", "en-US", 7400.5f)]
    [TestCase("7 400", "en-US", 7400f)]
    [TestCase("7,4", "ru-RU", 7.4f)]
    [TestCase("7.4", "ru-RU", 7.4f)]
    [TestCase("7.400,5", "ru-RU", 7400.5f)]
    [TestCase("1,000,000", "ru-RU", 1000000f)]
    [TestCase("abc", "en-US", null)]
    public void CalculatorReadsNumbersAsTyped(string text, string culture, float? expected)
    {
        var value = KsGuidePhaseCalculatorEmbed.ParseNumber(text, new CultureInfo(culture));
        Assert.That(value, expected is { } number ? Is.EqualTo(number).Within(0.001f) : Is.Null, $"\"{text}\" in {culture} was read wrong.");
    }
}
