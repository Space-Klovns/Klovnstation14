using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client.LateJoin;
using Content.Client.UserInterface.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Reflection;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     A window in a margin box with a size of its own can't be resized: made smaller than the box, it slides instead.
/// </summary>
[TestOf(typeof(Content.Client._KS14.Tgui.KsWindowPlacement))]
public sealed class KsWindowResizeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>
    ///     Windows that can't be opened bare. <see cref="LateJoinGui"/> logs a warning when there are no stations, which fails a
    ///         test.
    /// </summary>
    private static readonly HashSet<Type> Skipped =
    [
        typeof(LateJoinGui),
    ];

    private static readonly Vector2 OpeningSize = new(400f, 300f);
    private static readonly Vector2 ChosenSize = new(300f, 200f);

    /// <summary>
    ///     Setting the size is what dragging an edge does. The box is given before opening, as a window's constructor can.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public async Task ASizedMarginBoxDoesNotStopResizing(bool tgui, bool fancy)
    {
        await OverrideCVar(Side.Client, Content.Shared._KS14.CCVar.KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2); // The theme restyles on the frame after the cvar changes.

        BaseWindow window = null;
        await Client.WaitPost(() =>
        {
            window = fancy ? new FancyWindow() : new DefaultWindow();
            window.MinSize = new Vector2(100f, 100f);
            window.SetSize = OpeningSize;
            LayoutContainer.SetMarginRight(window, OpeningSize.X);
            LayoutContainer.SetMarginBottom(window, OpeningSize.Y);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(5);

        var corner = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Size, Is.EqualTo(OpeningSize), "The window didn't open at its own size");
            corner = window.Position;
            window.SetSize = ChosenSize;
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(window.Size, Is.EqualTo(ChosenSize), "The window couldn't be made smaller");
                Assert.That(window.Position, Is.EqualTo(corner), "Resizing the window moved its corner");
            });

            window.Close();
            window.OpenCentered();
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Size, Is.EqualTo(ChosenSize), "Reopening the window lost the chosen size");
            window.Close();
        });
    }

    /// <summary>
    ///     Every window that can be built empty, since any of them can write a margin box after the point where it's emptied
    ///         for them. The box is read without layout, which some windows with no state can't go through.
    /// </summary>
    [Test]
    public async Task EveryWindowOpensWithAnEmptyMarginBox()
    {
        var reflectionManager = Client.ResolveDependency<IReflectionManager>();
        var modLoader = Client.ResolveDependency<IModLoader>();
        var typeFactory = Client.ResolveDependency<IDynamicTypeFactory>();

        await Client.WaitAssertion(() =>
        {
            var failures = new List<string>();

            foreach (var baseType in new[] { typeof(FancyWindow), typeof(DefaultWindow) })
            {
                foreach (var type in reflectionManager.GetAllChildren(baseType))
                {
                    if (type.IsAbstract || Skipped.Contains(type) || !modLoader.IsContentType(type) ||
                        type.GetConstructor(Type.EmptyTypes) == null)
                        continue;

                    try
                    {
                        var window = (BaseWindow)typeFactory.CreateInstance(type, oneOff: true);
                        window.OpenCentered();

                        if (HasSizedMarginBox(window))
                            failures.Add($"{type.Name} has a margin box with a size of its own");

                        window.Close();
                    }
                    catch (Exception exception)
                    {
                        failures.Add($"{type.Name} threw while opening: {exception}");
                    }
                }
            }

            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        });
    }

    /// <summary>
    ///     Axes with differing anchors are meant to stretch, so their margins say nothing.
    /// </summary>
    private static bool HasSizedMarginBox(BaseWindow window)
    {
        return IsSized(window, LayoutContainer.AnchorLeftProperty, LayoutContainer.AnchorRightProperty,
                   LayoutContainer.MarginLeftProperty, LayoutContainer.MarginRightProperty)
               || IsSized(window, LayoutContainer.AnchorTopProperty, LayoutContainer.AnchorBottomProperty,
                   LayoutContainer.MarginTopProperty, LayoutContainer.MarginBottomProperty);
    }

    private static bool IsSized(
        BaseWindow window,
        Robust.Client.UserInterface.AttachedProperty startAnchor,
        Robust.Client.UserInterface.AttachedProperty endAnchor,
        Robust.Client.UserInterface.AttachedProperty startMargin,
        Robust.Client.UserInterface.AttachedProperty endMargin)
    {
        return window.GetValue<float>(startAnchor) == window.GetValue<float>(endAnchor)
               && !MathHelper.CloseTo(window.GetValue<float>(startMargin), window.GetValue<float>(endMargin), 0.01f);
    }
}
