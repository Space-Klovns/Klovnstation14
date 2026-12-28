using System.Numerics;
using Content.Shared._KS14.Fluidmos.Vapor;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     A chunk of haze as it is on screen, on its way to how it was last sent.
/// </summary>
public sealed class KsVaporHazeFade
{
    /// <summary>
    ///     Difference that is no longer seen, so that a fade ends.
    /// </summary>
    private const float Unseen = 0.004f;

    /// <summary>
    ///     By tile as in <see cref="KsVaporHazeChunk.Tiles"/>: color in linear space, and thickness from 0 to 1.
    /// </summary>
    public readonly Vector4[] Shown = new Vector4[KsVaporHazeChunk.Size * KsVaporHazeChunk.Size];

    private readonly Vector4[] _target = new Vector4[KsVaporHazeChunk.Size * KsVaporHazeChunk.Size];

    /// <summary>
    ///     Whether it looks as it was last sent.
    /// </summary>
    public bool Done { get; private set; } = true;

    /// <summary>
    ///     Whether it is on its way to nothing, or there.
    /// </summary>
    public bool Clearing { get; private set; } = true;

    /// <param name="chunk">Null for a chunk that is gone.</param>
    public void SetTarget(KsVaporHazeChunk? chunk)
    {
        Done = false;
        Clearing = chunk == null;
        for (var i = 0; i < _target.Length; i++)
        {
            // What clears up keeps its color while it does.
            if (chunk == null || chunk.Tiles[i].IsClear)
            {
                _target[i] = Shown[i] with { W = 0f };
                continue;
            }

            var haze = chunk.Tiles[i].ToVector();
            _target[i] = Color.FromSrgb(new Color(haze)).RGBA with { W = haze.W };
            if (Shown[i].W <= 0f)
                Shown[i] = _target[i] with { W = 0f };
        }
    }

    /// <param name="fraction">How much of the way left to go, from 0 to 1.</param>
    public void Advance(float fraction)
    {
        Done = true;
        for (var i = 0; i < Shown.Length; i++)
        {
            var difference = _target[i] - Shown[i];
            if (difference == Vector4.Zero)
                continue;

            if (Vector4.Abs(difference) is { X: < Unseen, Y: < Unseen, Z: < Unseen, W: < Unseen })
            {
                Shown[i] = _target[i];
                continue;
            }

            Shown[i] += difference * fraction;
            Done = false;
        }
    }
}
