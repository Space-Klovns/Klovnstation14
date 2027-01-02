#nullable enable
using Content.Server._KS14.GunBalance;

namespace Content.IntegrationTests.Tests._KS14.GunBalance;

/// <summary>
///     The price curve of <c>ks_gunbalance</c>, without a server.
/// </summary>
[TestFixture]
[TestOf(typeof(KsGunBalanceSystem))]
public sealed class KsGunBalancePriceTest
{
    /// <summary>
    ///     The price is the anchor's at the anchor's score, scales with the exponent, and a score of nothing is no price.
    /// </summary>
    [Test]
    public void TestPriceCurve()
    {
        Assert.That(KsGunBalanceSystem.GetPrice(2f, 2f, 700, 1.25f), Is.EqualTo(700));
        Assert.That(KsGunBalanceSystem.GetPrice(4f, 2f, 700, 1f), Is.EqualTo(1400));
        Assert.That(KsGunBalanceSystem.GetPrice(4f, 2f, 700, 2f), Is.EqualTo(2800));
        Assert.That(KsGunBalanceSystem.GetPrice(0f, 2f, 700, 1f), Is.EqualTo(0));

        // The knee: below it the one exponent, above it the knee's price on the upper exponent.
        Assert.That(KsGunBalanceSystem.GetPrice(3f, 2f, 700, 1f, kneeScore: 4f, upperExponent: 3f), Is.EqualTo(1050));
        Assert.That(KsGunBalanceSystem.GetPrice(8f, 2f, 700, 1f, kneeScore: 4f, upperExponent: 3f), Is.EqualTo(11200));
        Assert.That(KsGunBalanceSystem.GetPrice(8f, 2f, 700, 1f), Is.EqualTo(2800));
    }
}
