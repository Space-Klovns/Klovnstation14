using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     <see cref="KsTguiSpillBox"/> with plain children: the box is as wide as its core, and a wider row under it is centred
///         and spills at both sides.
/// </summary>
[TestOf(typeof(KsTguiSpillBox))]
public sealed class KsTguiSpillTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task WiderRowSpillsAtBothSidesAndTheBoxStaysCoreWide()
    {
        await Client.WaitPost(() =>
        {
            var core = new Control { MinSize = new Vector2(40f, 40f) };
            var wide = new Control { MinSize = new Vector2(100f, 10f) };
            var box = new KsTguiSpillBox { Core = core, Spill = wide, Gap = 2f };
            box.Measure(Vector2.PositiveInfinity);

            Assert.That(box.DesiredSize, Is.EqualTo(new Vector2(40f, 52f)), "Core-wide, with the row under the core.");
            box.Arrange(UIBox2.FromDimensions(Vector2.Zero, box.DesiredSize));
            Assert.That(wide.Position, Is.EqualTo(new Vector2(-30f, 42f)), "Centred, 30 spilling each side.");
            Assert.That(wide.Size.X, Is.EqualTo(100f));

            Assert.That(HasPoint(box, new Vector2(-20f, 45f)), "A point in the spill, outside the core, hits.");
            Assert.That(HasPoint(box, new Vector2(-20f, 5f)), Is.False, "Beside the core, off the spill row, does not.");

            var narrow = new Control { MinSize = new Vector2(10f, 10f) };
            box.Spill = narrow;
            box.Measure(Vector2.PositiveInfinity);
            box.Arrange(UIBox2.FromDimensions(Vector2.Zero, box.DesiredSize));
            Assert.That(narrow.Position.X, Is.EqualTo(0f), "A narrow row keeps the core's width.");
            Assert.That(narrow.Size.X, Is.EqualTo(40f));
        });
    }

    private static bool HasPoint(Control control, Vector2 point)
    {
        var method = typeof(Control).GetMethod("HasPoint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return (bool)method.Invoke(control, new object[] { point })!;
    }
}
