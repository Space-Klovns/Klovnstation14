#nullable enable
using System.Linq;
using Content.Client._KS14.Portal;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.IntegrationTests.Tests._KS14.Portal;

/// <summary>
///     Where the picture drawn through a view portal comes among the overlays.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPortalOverlay))]
public sealed class KsPortalOverlayTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    /// <summary>
    ///     A screen effect only reaches what was drawn before it, and overlays with the same
    ///         <see cref="Overlay.ZIndex"/> draw in no set order.
    /// </summary>
    [Test]
    public async Task ScreenEffectsDrawOverThePortalView()
    {
        await Client.WaitAssertion(() =>
        {
            var overlayManager = Client.ResolveDependency<IOverlayManager>();
            var portalZIndex = overlayManager.GetOverlay<KsPortalOverlay>().ZIndex ?? 0;
            var screenEffects = overlayManager.AllOverlays
                .Where(overlay => (overlay.Space & OverlaySpace.WorldSpace) != 0 && overlay.RequestScreenTexture)
                .ToList();

            Assert.That(screenEffects, Is.Not.Empty, "precondition: no screen effect to compare with");

            using (Assert.EnterMultipleScope())
            {
                foreach (var effect in screenEffects)
                    Assert.That(effect.ZIndex ?? 0, Is.GreaterThan(portalZIndex), $"{effect.GetType().Name} may draw before the portal view");
            }
        });
    }
}
