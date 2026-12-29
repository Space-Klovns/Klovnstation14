#nullable enable
using System.Collections.Generic;
using Robust.Client.UserInterface;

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
}
