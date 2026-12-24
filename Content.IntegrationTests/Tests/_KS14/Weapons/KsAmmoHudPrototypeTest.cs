using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged.AmmoHud;
using Content.Shared.Overlays;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Security's and the syndicate's combat eyewear counts rounds, each side's in its own colour, and still does what
///         upstream has it do.
/// </summary>
public sealed class KsAmmoHudPrototypeTest : GameTest
{
    private static readonly EntProtoId[] Security =
        ["ClothingEyesHudSecurity", "ClothingEyesGlassesSecurity", "ClothingEyesHudMedSec", "ClothingEyesEyepatchHudSecurity"];

    private static readonly EntProtoId[] Syndicate =
        ["ClothingEyesHudSyndicate", "ClothingEyesHudSyndicateAgent", "ClothingEyesGlassesHiddenSecurity"];

    [Test]
    public void CombatEyewearCountsRounds()
    {
        Assert.Multiple(() =>
        {
            foreach (var id in Security)
                Assert.That(GetComponent(id).Color, Is.EqualTo(new KsShowAmmoHudComponent().Color), id.Id);

            foreach (var id in Syndicate)
                Assert.That(GetComponent(id).Color, Is.Not.EqualTo(new KsShowAmmoHudComponent().Color), $"{id} is lit in security's colour");
        });
    }

    private KsShowAmmoHudComponent GetComponent(EntProtoId id)
    {
        var prototype = CProtoMan.Index(id);
        Assert.That(prototype.HasComp<ShowJobIconsComponent>(CEntMan.ComponentFactory), $"{id} lost upstream's icons");
        Assert.That(prototype.TryComp<KsShowAmmoHudComponent>(out var showAmmoHudComponent, CEntMan.ComponentFactory), $"{id} does not count rounds");
        return showAmmoHudComponent;
    }
}
