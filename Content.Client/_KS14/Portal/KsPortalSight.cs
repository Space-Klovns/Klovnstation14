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
    private const int Refinements = 7;

    /// <summary>
    ///     How much of the doorway has to be seen, about its centre. Its very ends usually lie against the walls it
    ///         is set in.
    /// </summary>
    private const float SeenPartOfDoorway = 0.9f;

    /// <summary>
    ///     How far from every wall sight has to start, in tiles.
    /// </summary>
    /// <remarks>
    ///     A wall's face takes up nearly half a turn of an eye right against it. The engine's shadow depth shader takes
    ///         that for a face that wraps round behind the eye, and hides the side without the wall: everything went black
    ///         for the frames a moving viewer's sight started within 0.0005 of a wall a tile long. The limit grows with
    ///         the length of the wall.
    /// </remarks>
    public const float WallMargin = 0.1f;

    /// <summary>
    ///     The viewer's own spot carried through the portal, or if something over there would hide the doorway from it, the
    ///         nearest spot to it on the way to the doorway from which nothing does. Always <see cref="WallMargin"/> clear
    ///         of walls.
    /// </summary>
    /// <remarks>
    ///     The viewer is not really over there, and what stands behind the far doorway is not in their way: the wall a
    ///         portal is set against would otherwise black out the whole window. At worst this is the doorway itself, or
    ///         right past it if a wall is right behind it, and null if neither is clear of walls.
    /// </remarks>
    /// <param name="viewer">The viewer, carried through the portal.</param>
    /// <param name="doorwayStart">One end of the doorway, carried through the portal.</param>
    /// <param name="isClear">Whether nothing blocks sight between two points.</param>
    /// <param name="isOpen">Whether a point is outside of every wall, and no wall is within a distance of it.</param>
    public static Vector2? FindOrigin<TState>(
        Vector2 viewer,
        Vector2 doorwayStart,
        Vector2 doorwayEnd,
        TState state,
        Func<Vector2, Vector2, TState, bool> isClear,
        Func<Vector2, float, TState, bool> isOpen)
    {
        var centre = (doorwayStart + doorwayEnd) * 0.5f;
        var start = Vector2.Lerp(centre, doorwayStart, SeenPartOfDoorway);
        var end = Vector2.Lerp(centre, doorwayEnd, SeenPartOfDoorway);

        bool CanStartAt(Vector2 origin)
        {
            return isOpen(origin, WallMargin, state) &&
                   isClear(centre, origin, state) &&
                   isClear(start, origin, state) &&
                   isClear(end, origin, state);
        }

        if (CanStartAt(viewer))
            return viewer;

        var towardsDoorway = centre - viewer;
        var distance = towardsDoorway.Length();
        var steps = Math.Clamp((int)MathF.Ceiling(distance / StepLength), 1, MaximumSteps);

        for (var step = 1; step < steps; step++)
        {
            var clear = (float)step / steps;
            if (CanStartAt(Vector2.Lerp(viewer, centre, clear)))
                return Vector2.Lerp(viewer, centre, Refine((float)(step - 1) / steps, clear));
        }

        if (isOpen(centre, WallMargin, state))
            return centre;

        if (distance <= float.Epsilon)
            return null;

        var pastDoorway = centre + towardsDoorway / distance * (WallMargin * 2f);
        return isOpen(pastDoorway, WallMargin, state) ? pastDoorway : null;

        float Refine(float blocked, float clear)
        {
            for (var refinement = 0; refinement < Refinements; refinement++)
            {
                var middle = (blocked + clear) * 0.5f;
                if (CanStartAt(Vector2.Lerp(viewer, centre, middle)))
                    clear = middle;
                else
                    blocked = middle;
            }

            return clear;
        }
    }
}
