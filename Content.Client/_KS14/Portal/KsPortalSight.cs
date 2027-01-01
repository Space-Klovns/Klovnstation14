using System.Numerics;

namespace Content.Client._KS14.Portal;

/// <summary>
///     Where sight on the far side of a view portal starts, for the FOV of the picture drawn through it.
/// </summary>
public static class KsPortalSight
{
    /// <summary>
    ///     How far apart the spots between the viewer and the doorway are tried.
    /// </summary>
    private const float StepLength = 0.5f;

    private const int MaximumSteps = 24;

    /// <summary>
    ///     Halvings of the step the first clear spot was found in, so that the origin slides with a moving viewer instead
    ///         of jumping by a step.
    /// </summary>
    private const int Refinements = 4;

    /// <summary>
    ///     How much of the doorway has to be seen, about its centre. Its very ends usually lie against the walls it
    ///         is set in.
    /// </summary>
    private const float SeenPartOfDoorway = 0.9f;

    /// <summary>
    ///     The viewer's own spot carried through the portal, or if something over there would hide the doorway from it, the
    ///         nearest spot to it on the way to the doorway from which nothing does.
    /// </summary>
    /// <remarks>
    ///     The viewer is not really over there, and what stands behind the far doorway is not in their way: the wall a
    ///         portal is set against would otherwise black out the whole window. At worst this is the doorway itself, and
    ///         null if that is inside something too.
    /// </remarks>
    /// <param name="viewer">The viewer, carried through the portal.</param>
    /// <param name="doorwayStart">One end of the doorway, carried through the portal.</param>
    /// <param name="isClear">
    ///     Whether nothing blocks sight between two points. Between a point and itself, something does if the point is
    ///         inside of it.
    /// </param>
    public static Vector2? FindOrigin<TState>(
        Vector2 viewer,
        Vector2 doorwayStart,
        Vector2 doorwayEnd,
        TState state,
        Func<Vector2, Vector2, TState, bool> isClear)
    {
        var centre = (doorwayStart + doorwayEnd) * 0.5f;
        var start = Vector2.Lerp(centre, doorwayStart, SeenPartOfDoorway);
        var end = Vector2.Lerp(centre, doorwayEnd, SeenPartOfDoorway);

        bool SeesDoorway(Vector2 origin)
        {
            return isClear(centre, origin, state) && isClear(start, origin, state) && isClear(end, origin, state);
        }

        if (SeesDoorway(viewer))
            return viewer;

        var steps = Math.Clamp((int)MathF.Ceiling((viewer - centre).Length() / StepLength), 1, MaximumSteps);
        var blocked = 0f;

        for (var step = 1; step < steps; step++)
        {
            var clear = (float)step / steps;
            if (!SeesDoorway(Vector2.Lerp(viewer, centre, clear)))
            {
                blocked = clear;
                continue;
            }

            for (var refinement = 0; refinement < Refinements; refinement++)
            {
                var middle = (blocked + clear) * 0.5f;
                if (SeesDoorway(Vector2.Lerp(viewer, centre, middle)))
                    clear = middle;
                else
                    blocked = middle;
            }

            return Vector2.Lerp(viewer, centre, clear);
        }

        return isClear(centre, centre, state) ? centre : null;
    }
}
