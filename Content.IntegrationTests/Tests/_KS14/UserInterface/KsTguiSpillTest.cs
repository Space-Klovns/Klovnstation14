using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     <see cref="KsTguiSpillBox"/> with plain children: the box is as wide as its core, and a wider row under it is centred
///         and spills at both sides.
/// </summary>
[TestOf(typeof(KsTguiSpillBox))]
public sealed class KsTguiSpillTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true }; // Dirty: other tests' popups left in a shared client would take the clicks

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

            // The box takes no clicks of its own, and the engine looks into children outside a parent's rectangle, so a
            // clickable spill row is hit where it is drawn, outside the core, and nothing is hit beside the core.
            wide.MouseFilter = Control.MouseFilterMode.Stop;
            var uiManager = Client.ResolveDependency<IUserInterfaceManager>();
            // Whatever other tests left open must not sit over the box: windows live under WindowRoot, while popups
            //     and modals are its siblings under RootControl.
            var hidden = uiManager.RootControl.Children
                .Where(child => child != uiManager.WindowRoot && child.Visible)
                .Concat(uiManager.WindowRoot.Children.Where(child => child.Visible))
                .ToList();
            foreach (var other in hidden)
                other.Visible = false;
            uiManager.WindowRoot.AddChild(box);
            box.Measure(Vector2.PositiveInfinity);
            box.Arrange(UIBox2.FromDimensions(new Vector2(200f, 200f), box.DesiredSize));
            var windowId = uiManager.WindowRoot.Window!.Id;
            Control HitAt(Vector2 inBox) => uiManager.MouseGetControl(new ScreenCoordinates((box.GlobalPosition + inBox) * box.UIScale, windowId))!;
            Assert.That(HitAt(new Vector2(-20f, 45f)), Is.SameAs(wide), "A point in the spill, outside the core, hits it.");
            Assert.That(HitAt(new Vector2(-20f, 5f)), Is.Not.SameAs(wide), "Beside the core, off the spill row, does not.");
            box.Orphan();
            foreach (var other in hidden)
                other.Visible = true;

            var narrow = new Control { MinSize = new Vector2(10f, 10f) };
            box.Spill = narrow;
            box.Measure(Vector2.PositiveInfinity);
            box.Arrange(UIBox2.FromDimensions(Vector2.Zero, box.DesiredSize));
            Assert.That(narrow.Position.X, Is.EqualTo(0f), "A narrow row keeps the core's width.");
            Assert.That(narrow.Size.X, Is.EqualTo(40f));
        });
    }
}
