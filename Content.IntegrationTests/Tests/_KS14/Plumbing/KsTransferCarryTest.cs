using Content.Shared._KS14.Plumbing;
using Content.Shared.FixedPoint;
using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

[TestFixture]
[TestOf(typeof(KsTransferCarry))]
public sealed class KsTransferCarryTest
{
    /// <summary>
    ///     Many small steps add up to the rate, whatever each one rounds to.
    /// </summary>
    [TestCase(0.004f)]
    [TestCase(0.01f)]
    [TestCase(0.0167f)]
    [TestCase(0.333f)]
    public void StepsAddUpToTheRate(float step)
    {
        const int steps = 1000;
        var carry = 0f;
        var moved = FixedPoint2.Zero;
        for (var i = 0; i < steps; i++)
        {
            moved += KsTransferCarry.Take(step, ref carry);
        }

        Assert.That((float)moved, Is.EqualTo(step * steps).Within(0.02f));
    }
}
