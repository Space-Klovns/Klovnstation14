#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._Goobstation.Clothing.Components;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Flash.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flash;

/// <summary>
///     The engineering and Syndicate hardsuit helmets protect their wearer's eyes from welding and flashes, added to the
///         upstream helmets by a partial: each has what the partial adds, and what upstream gave it. A partial that
///         stopped applying looks exactly like the unmodified prototype.
/// </summary>
[TestFixture]
public sealed class KsHardsuitHelmetEyeProtectionTest : GameTest
{
    private static readonly EntProtoId[] Helmets =
    [
        "ClothingHeadHelmetHardsuitEngineering",
        "ClothingHeadHelmetHardsuitEngineeringWhite",
        "ClothingHeadHelmetHardsuitSyndie",
        "ClothingHeadHelmetHardsuitSyndieMedic",
        "ClothingHeadHelmetHardsuitSyndieElite",
        "ClothingHeadHelmetHardsuitSyndieCommander",
        "ClothingHeadHelmetHardsuitCybersun",
    ];

    [Test]
    public async Task HelmetsProtectTheEyes()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            foreach (var helmet in Helmets)
            {
                var prototype = SProtoMan.Index(helmet);
                Assert.That(prototype.TryGetComponent<FlashImmunityComponent>(out _, factory), Is.True, $"{helmet} must stop flashes.");
                Assert.That(prototype.TryGetComponent<EyeProtectionComponent>(out _, factory), Is.True, $"{helmet} must protect against welding.");
                // Declared by each helmet itself, not by a parent: gone if the partial replaced the helmet's components.
                Assert.That(prototype.TryGetComponent<ClothingGrantComponentComponent>(out _, factory), Is.True, $"{helmet} must keep upstream's components.");
            }
        });
    }
}
