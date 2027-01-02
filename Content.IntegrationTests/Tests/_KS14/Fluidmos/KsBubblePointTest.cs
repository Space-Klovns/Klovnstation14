#nullable enable
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     A mixture's bubble point, by the phase math alone, without a server.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPhaseMath))]
public sealed class KsBubblePointTest
{
    [Test]
    public void MinimumBoilingMixtureBubblesBelowBothBoilingPoints()
    {
        // Two parts that each boil at 400 K, strongly non-ideal (A = 1.5 there): half and half, its activity coefficients
        //      are e^(A/4) each.
        const float boilingPoint = 400f;
        const float entropy = KsFluidmos.DefaultVaporizationEntropy;
        var gamma = MathF.Exp(1.5f / 4f);
        ReadOnlySpan<float> activities = [0.5f * gamma, 0.5f * gamma];
        ReadOnlySpan<float> entropies = [entropy, entropy];
        ReadOnlySpan<float> boilingPoints = [boilingPoint, boilingPoint];

        var bubble = KsPhaseMath.BubbleTemperature(activities, entropies, boilingPoints, Atmospherics.OneAtmosphere, 420f);
        var bubblePressure = 2f * 0.5f * gamma * KsPhaseMath.SaturationPressure(entropy, boilingPoint, bubble);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bubble, Is.LessThan(boilingPoint - 5f), "A minimum-boiling mixture doesn't boil below its parts.");
            Assert.That(bubblePressure, Is.EqualTo(Atmospherics.OneAtmosphere).Within(0.5f), "The bubble point isn't where the mixture's vapor pressure meets the pressure.");
        }
    }
}
