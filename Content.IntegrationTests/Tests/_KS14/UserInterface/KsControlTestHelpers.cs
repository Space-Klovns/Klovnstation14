#nullable enable
using System.Collections.Generic;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

public static class KsControlTestHelpers
{
    /// <summary>
    ///     Every <typeparamref name="T"/> below <paramref name="root"/>, itself not included, parents before children.
    /// </summary>
    public static IEnumerable<T> Descendants<T>(Control root) where T : Control
    {
        foreach (var child in root.Children)
        {
            if (child is T match)
                yield return match;

            foreach (var inner in Descendants<T>(child))
                yield return inner;
        }
    }

    public static void AssertColor(Color actual, Color expected, string what, float within = 0.012f)
    {
        Assert.That(actual.R, Is.EqualTo(expected.R).Within(within), what + " red");
        Assert.That(actual.G, Is.EqualTo(expected.G).Within(within), what + " green");
        Assert.That(actual.B, Is.EqualTo(expected.B).Within(within), what + " blue");
    }
}
