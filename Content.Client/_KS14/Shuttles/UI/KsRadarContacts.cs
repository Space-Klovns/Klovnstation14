using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     The radar's sensor contact layer: marks each contact with a blip, a silhouette, a rim marker or a bearing wedge,
///         and remembers where each one landed, for the hover tooltip.
/// </summary>
/// <param name="drawGrid">Draws a grid's tiles with the given grid-to-view matrix.</param>
public sealed class KsRadarContacts(
    IEntityManager entityManager,
    SharedTransformSystem transformSystem,
    KsContactLabels labels,
    Action<DrawingHandleScreen, Matrix3x2, Entity<MapGridComponent>, Color> drawGrid)
{
    /// <summary>Liveness edge detector driving the contact ping and the ghost fade.</summary>
    private readonly KsContactTransitions _transitions = new();

    /// <summary>Where each contact was drawn this frame.</summary>
    public readonly List<(Vector2 ScreenPos, KsSensorContactState Contact)> Hits = new();

    /// <summary>Takes one state push's contacts.</summary>
    public void Update(List<KsSensorContactState>? contacts, TimeSpan now) => _transitions.Update(contacts, now);

    /// <param name="drawnHulls">The grids whose real hull is already drawn this frame.</param>
    public void Draw(DrawingHandleScreen handle, in KsScopeFrame frame, List<KsSensorContactState>? contacts, HashSet<NetEntity> drawnHulls)
    {
        Hits.Clear();

        if (contacts == null)
            return;

        foreach (var contact in contacts)
        {
            // Colour by the sensor tier that found it, an ally self-report overriding
            // to the friendly colour.
            var tierColor = contact.IsAlly() ? frame.Hud.Ally : frame.Hud.GetContactColor(contact.Type);
            var color = DisplayColor(frame, contact, tierColor);

            // A bearing-quality contact has no position at all (the state's position
            // block is zeroed server-side): it renders purely as its single wedge.
            if (contact.Quality == KsPositionQuality.Bearing)
                DrawBearing(handle, frame, contact, color);
            else if (drawnHulls.Contains(contact.Grid))
                DrawOnHull(handle, frame, contact, color, tierColor);
            else
                DrawEstimate(handle, frame, contact, color, tierColor);
        }
    }

    /// <summary>
    ///     A contact whose real hull is already on the scope: only its text and ping are added, at the live client-side
    ///         centre of mass, which is fresher than the last sensor push.
    /// </summary>
    private void DrawOnHull(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Color color, Color tierColor)
    {
        if (!entityManager.TryGetEntity(contact.Grid, out var gridUid) ||
            !entityManager.TryGetComponent(gridUid.Value, out PhysicsComponent? gridPhysics))
            return;

        var centre = frame.ToView(Vector2.Transform(gridPhysics.LocalCenter, transformSystem.GetWorldMatrix(gridUid.Value)));
        if (frame.ClampToRim(centre, out var rimPos))
        {
            DrawRimMarker(handle, frame, contact, rimPos, color, tierColor);
            return;
        }

        Mark(handle, frame, contact, centre, tierColor);

        // Fog of war removed the stock IFF label, so the readout carries the
        // name and coordinates for live hulls too.
        labels.DrawReadout(handle, frame, contact, contact.EstimatedPosition(frame.CurTime), color, besideHull: true);
    }

    /// <summary>
    ///     A contact known only from its state. Dead-reckoned between pushes: every drawn element of it (blip,
    ///         outline, markers, anchors) uses the same estimate so nothing shears apart.
    /// </summary>
    private void DrawEstimate(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Color color, Color tierColor)
    {
        var estimatedPosition = contact.EstimatedPosition(frame.CurTime);
        var pos = frame.ToView(estimatedPosition);

        if (frame.ClampToRim(pos, out var rimPos))
        {
            DrawRimMarker(handle, frame, contact, rimPos, color, tierColor);
            return;
        }

        // A silhouette is drawn only when the sensor is authorized to reveal it. A withheld one
        // (RenderMode.Blip, e.g. RevealSilhouette off) is only ever an anonymous dot, never the
        // real hull, even if the grid is loaded.
        if (contact.RenderMode == KsContactRenderMode.Outline)
        {
            DrawSilhouette(handle, frame, contact, estimatedPosition, color);
            handle.DrawCircle(pos, 2f, color, true);
        }
        else
        {
            handle.DrawCircle(pos, 4f, color, true);
        }

        if (contact.Live && !contact.Static)
            DrawMotion(handle, frame, contact, estimatedPosition, pos, color);

        labels.DrawReadout(handle, frame, contact, estimatedPosition, color, besideHull: false);
        Mark(handle, frame, contact, pos, tierColor);
    }

    /// <summary>
    ///     The compact marker (name + coords) of a contact off the view box. Nothing is culled; a contact
    ///         that leaves the box is pinned to the edge, not hidden.
    /// </summary>
    private void DrawRimMarker(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 rimPos, Color color, Color tierColor)
    {
        handle.DrawCircle(rimPos, 3f, color, true);
        labels.DrawRimLabel(handle, frame, contact, rimPos, color);
        Mark(handle, frame, contact, rimPos, tierColor);
    }

    /// <summary>
    ///     The real hull at the estimated pose when the grid is loaded, so its tiles draw where the track puts it and not
    ///         where the still-moving grid now is; otherwise, beyond PVS, the last-known bounding rectangle.
    /// </summary>
    private void DrawSilhouette(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 estimatedPosition, Color color)
    {
        if (entityManager.TryGetEntity(contact.Grid, out var gridUid) &&
            entityManager.TryGetComponent(gridUid.Value, out MapGridComponent? gridComponent))
        {
            var gridToWorld = Matrix3x2.CreateTranslation(-contact.LocalCenter) * Matrix3Helpers.CreateTransform(estimatedPosition, contact.Rotation);
            drawGrid(handle, gridToWorld * frame.WorldToView, (gridUid.Value, gridComponent), color);
            return;
        }

        var (bottomLeft, bottomRight, topRight, topLeft) = frame.SilhouetteCorners(contact, estimatedPosition);
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, new[] { bottomLeft, bottomRight, topRight, topLeft, bottomLeft }, color);
    }

    /// <summary>A moving track's heading, and its velocity fainter.</summary>
    private static void DrawMotion(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 estimatedPosition, Vector2 pos, Color color)
    {
        var headingEnd = frame.ToView(estimatedPosition + contact.Rotation.RotateVec(new Vector2(0f, -4f)));
        handle.DrawLine(pos, headingEnd, color);

        if (contact.LinearVelocity.LengthSquared() <= 0.01f)
            return;

        var velocityEnd = frame.ToView(estimatedPosition + contact.LinearVelocity * 3f);
        handle.DrawLine(pos, velocityEnd, color.WithAlpha(0.5f));
    }

    /// <summary>
    ///     Draws a Bearing-quality contact: a wedge from the measuring grid along the
    ///         measured direction, plus a rim marker and label where the centreline leaves the view.
    ///         Range is unknown, so nothing is drawn AT the target and the label shows a bearing instead
    ///         of coordinates. A strobe-less contact (a bearing relayed by an ally this
    ///         grid cannot place) draws nothing. Only a live track earns the wedge;
    ///         a memory strobe keeps just the rim marker and label.
    /// </summary>
    private void DrawBearing(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Color color)
    {
        if (contact.Bearing is not { } strobe)
            return;

        var apex = frame.ToView(strobe.Origin);

        // Far enough that every ray crosses the rim from anywhere in the view; the
        // control clips its own drawing, so overshoot costs nothing.
        var reach = frame.PixelSize.X + frame.PixelSize.Y;
        var centreEnd = apex + frame.ViewDirection(strobe.Origin, (float) strobe.Bearing.Theta) * reach;

        // The filled wedge is an emission claim, so once the track goes stale it
        // fades out with the ghost transition instead of squatting on the scope
        // forever; the rim marker and label below stay as the remembered bearing.
        var wedgeAlpha = contact.Live ? 1f
            : GhostFade(frame, contact) is { } fade ? 1f - fade
            : 0f;

        if (wedgeAlpha > 0f)
            DrawWedge(handle, frame, strobe, apex, centreEnd, reach, color, wedgeAlpha);

        // Marked where the centreline actually leaves the view box: a relayed apex can
        // sit off-screen with only part of the ray crossing, where a naive centre-clamp
        // would float the marker mid-view. Doubles as the hover spot.
        if (!frame.TryGetRayExit(apex, centreEnd - apex, out var rimPos))
            return;

        handle.DrawCircle(rimPos, 3f, color, true);
        labels.DrawBearingRimLabel(handle, frame, contact, strobe, rimPos, color);
        Mark(handle, frame, contact, rimPos, color);
    }

    /// <summary>
    ///     The strobe's wedge, its half-width the sensor's accuracy. Translucent fill and dim edges echo the sensor-cone
    ///         style so it reads as "somewhere in this direction"; the centreline is the actual track.
    /// </summary>
    private static void DrawWedge(DrawingHandleScreen handle, in KsScopeFrame frame, KsBearingLine strobe, Vector2 apex, Vector2 centreEnd, float reach, Color color, float alpha)
    {
        var bearing = (float) strobe.Bearing.Theta;
        var half = MathHelper.DegreesToRadians(MathF.Max(0.5f, strobe.AccuracyDeg));
        var leftEnd = apex + frame.ViewDirection(strobe.Origin, bearing - half) * reach;
        var rightEnd = apex + frame.ViewDirection(strobe.Origin, bearing + half) * reach;

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, new[] { apex, leftEnd, rightEnd }, color.WithAlpha(frame.Hud.ConeFillAlpha * alpha));
        handle.DrawPrimitives(DrawPrimitiveTopology.LineStrip, new[] { leftEnd, apex, rightEnd }, color.WithAlpha(frame.Hud.ConeLineAlpha * alpha));
        handle.DrawLine(apex, centreEnd, color.WithAlpha(color.A * alpha));
    }

    /// <summary>
    ///     The contact's colour this frame: the tier colour riding the phosphor afterglow
    ///         while live, or the memory-ghost tone, reached through a short fade when the
    ///         client saw the track go stale rather than an instant snap.
    /// </summary>
    private Color DisplayColor(in KsScopeFrame frame, KsSensorContactState contact, Color tierColor)
    {
        if (contact.Live)
        {
            var glow = frame.Hud.Afterglow.Eval(Math.Max(0d, (frame.CurTime - contact.LastSeen).TotalSeconds), frame.ReducedMotion);
            return new Color(
                Math.Clamp(tierColor.R * glow, 0f, 1f),
                Math.Clamp(tierColor.G * glow, 0f, 1f),
                Math.Clamp(tierColor.B * glow, 0f, 1f),
                tierColor.A);
        }

        var dimmed = frame.Hud.Dim(tierColor);
        return GhostFade(frame, contact) is { } fade ? Color.InterpolateBetween(tierColor, dimmed, fade) : dimmed;
    }

    /// <summary>
    ///     How far a contact that this client saw go stale has faded into a memory ghost, 0 to 1. Null when there is
    ///         no fade to show and it is simply a ghost.
    /// </summary>
    private float? GhostFade(in KsScopeFrame frame, KsSensorContactState contact)
    {
        var duration = frame.Hud.GhostFade;
        if (_transitions.BecameGhost(contact.Grid) is not { } ghostAt || frame.ReducedMotion || duration <= TimeSpan.Zero)
            return null;

        return (float) Math.Clamp((frame.CurTime - ghostAt) / duration, 0d, 1d);
    }

    /// <summary>
    ///     Makes the contact hoverable at <paramref name="pos"/>, and draws one frame of the expanding ring around one
    ///         that just appeared or came back live.
    /// </summary>
    private void Mark(DrawingHandleScreen handle, in KsScopeFrame frame, KsSensorContactState contact, Vector2 pos, Color pingColor)
    {
        Hits.Add((pos, contact));

        var duration = frame.Hud.PingDuration;
        if (frame.ReducedMotion || duration <= TimeSpan.Zero || _transitions.BecameLive(contact.Grid) is not { } start)
            return;

        var progress = (float) ((frame.CurTime - start) / duration);
        KsInstrumentDraw.DrawPing(handle, pos, progress, pingColor, frame.UIScale, frame.Hud.PingAlpha);
    }
}
