using System.Diagnostics.CodeAnalysis;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Graphics;

/// <summary>
///     Render targets kept from one draw to the next, one for each thing drawn into its own: made again when the thing
///         changes size, and let go once it has not been drawn for a while, so that what is deleted or left behind does
///         not hold on to video memory.
/// </summary>
/// <param name="create">Makes the target for a key at a size, in pixels, which is never empty.</param>
/// <param name="maxUnusedDraws">How many draws in a row a target goes unused before it is let go.</param>
public sealed class KsRenderTargetCache<TKey>(Func<TKey, Vector2i, IRenderTexture> create, int maxUnusedDraws) : IDisposable
    where TKey : notnull
{
    private readonly Dictionary<TKey, (IRenderTexture Target, int LastDraw)> _targets = [];
    private int _draw;

    public int Count => _targets.Count;

    /// <summary>
    ///     Lets go of the targets that have gone unused too long. Call it once a draw, before resolving any, as what is
    ///         used in a draw must outlive it.
    /// </summary>
    public void BeginDraw()
    {
        _draw++;

        foreach (var (key, (target, lastDraw)) in _targets)
        {
            if (_draw - lastDraw <= maxUnusedDraws)
                continue;

            target.Dispose();
            _targets.Remove(key);
        }
    }

    /// <summary>
    ///     The target for <paramref name="key"/>, at exactly <paramref name="size"/>.
    /// </summary>
    /// <returns>False if the size is empty, as of a sprite with no layer showing: there is no target of that size.</returns>
    public bool Resolve(TKey key, Vector2i size, [NotNullWhen(true)] out IRenderTexture? target)
    {
        target = null;
        if (size.X <= 0 || size.Y <= 0)
            return false;

        if (_targets.TryGetValue(key, out var entry) && entry.Target.Size == size)
        {
            target = entry.Target;
        }
        else
        {
            entry.Target?.Dispose();
            target = create(key, size);
        }

        _targets[key] = (target, _draw);
        return true;
    }

    public void Dispose()
    {
        foreach (var (target, _) in _targets.Values)
            target.Dispose();

        _targets.Clear();
    }
}
