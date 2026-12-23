using System.Numerics;
using Content.Shared._KS14.VentCrawling;
using Content.Shared.Pinpointer;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Utility;

namespace Content.Client._KS14.VentCrawling;

/// <summary>
/// Shows a player who is in the pipes where these lead: the pipes, the outlets, themselves and their route.
/// </summary>
public sealed partial class KsVentOverlay : Overlay
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;

    private static readonly ResPath FontPath = new("/Fonts/NotoSans/NotoSans-Regular.ttf");
    private static readonly Color PipeColor = Color.LightSkyBlue.WithAlpha(0.45f);
    private static readonly Color RouteColor = Color.Gold.WithAlpha(0.9f);
    private static readonly Color OpenColor = Color.LimeGreen;
    private static readonly Color ShutColor = Color.IndianRed;
    private static readonly Color LabelBackground = Color.Black.WithAlpha(0.85f);

    private Font? _font;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public KsVentOverlay()
    {
        // Below popups, which say why an outlet was refused.
        ZIndex = -1;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
        => args.ViewportControl is Control && _entityManager.System<KsVentCrawlingSystem>().TryGetLocalCrawler(out _);

    protected override void Draw(in OverlayDrawArgs args)
    {
        // Looked up on each use: an overlay may outlive the systems of a connection.
        var crawlingSystem = _entityManager.System<KsVentCrawlingSystem>();
        if (args.ViewportControl is not Control control || !crawlingSystem.TryGetLocalCrawler(out var entity))
            return;

        var handle = args.ScreenHandle;
        var gridToScreen = crawlingSystem.GetGridToScreen(entity, args.ViewportControl);
        var topology = entity.Comp2.Topology;
        foreach (var edge in topology.Edges)
            DrawPipe(handle, topology.GetPosition(edge.From), topology.GetPosition(edge.To), gridToScreen, PipeColor);

        var position = topology.GetPosition(crawlingSystem.GetLocation(entity, out var resting));
        if (!resting)
            DrawRoute(handle, entity, gridToScreen);

        var scale = control.UIScale;
        var markers = crawlingSystem.GetMarkers(entity, control, gridToScreen);
        foreach (var marker in markers)
        {
            var color = entity.Comp2.Outlets[marker.Outlet].Open ? OpenColor : ShutColor;
            handle.DrawCircle(marker.Position, (marker.AtEdge ? 6f : 10f) * scale, color.WithAlpha(0.6f));
            handle.DrawCircle(marker.Position, (marker.AtEdge ? 6f : 10f) * scale, color, filled: false);
        }

        handle.DrawCircle(Vector2.Transform(position, gridToScreen), 5f * scale, Color.White);

        // The way out is named without being pointed at.
        var here = crawlingSystem.TryGetOutletHere(entity, out var outlet) ? outlet : -1;
        var hovered = KsVentCrawlingSystem.Pick(markers, _inputManager.MouseScreenPosition.Position, scale);
        foreach (var marker in markers)
        {
            if (marker.Outlet == here || marker.Outlet == hovered?.Outlet)
                DrawLabel(handle, crawlingSystem, entity, marker, control);
        }
    }

    private static void DrawPipe(DrawingHandleScreen handle, Vector2 from, Vector2 to, Matrix3x2 gridToScreen, Color color)
    {
        var start = Vector2.Transform(from, gridToScreen);
        var end = Vector2.Transform(to, gridToScreen);
        // Two lines side by side, as a line is always one pixel wide.
        handle.DrawLine(start, end, color);
        handle.DrawLine(start + Vector2.One, end + Vector2.One, color);
    }

    private static void DrawRoute(
        DrawingHandleScreen handle,
        Entity<KsVentCrawlingComponent, KsVentMapComponent> entity,
        Matrix3x2 gridToScreen)
    {
        var topology = entity.Comp2.Topology;
        var from = topology.GetPosition(entity.Comp1.Origin);
        foreach (var vertex in entity.Comp1.Path)
        {
            var to = topology.GetPosition(vertex);
            DrawPipe(handle, from, to, gridToScreen, RouteColor);
            from = to;
        }
    }

    private void DrawLabel(
        DrawingHandleScreen handle,
        KsVentCrawlingSystem crawlingSystem,
        Entity<KsVentCrawlingComponent, KsVentMapComponent> entity,
        KsVentCrawlingSystem.Marker marker,
        Control viewport)
    {
        var scale = viewport.UIScale;
        _font ??= new VectorFont(_resourceCache.GetResource<FontResource>(FontPath), 11);
        var outlet = entity.Comp2.Outlets[marker.Outlet];
        var label = Loc.GetString(crawlingSystem.GetOutletLabel(entity, marker.Outlet),
            ("location", GetLocationName(entity, entity.Comp2.Topology.GetPosition(outlet.Vertex))),
            ("distance", (int)MathF.Round(marker.Distance)));

        // Below the marker, as popups are drawn over the place itself.
        var size = handle.GetDimensions(_font, label, scale);
        var view = (UIBox2)viewport.GlobalPixelRect;
        var start = marker.Position + new Vector2(-size.X / 2f, 18f * scale);
        start.X = Math.Clamp(start.X, view.Left, Math.Max(view.Left, view.Right - size.X));
        if (start.Y + size.Y > view.Bottom)
            start.Y = marker.Position.Y - 18f * scale - size.Y;

        var padding = new Vector2(4f, 2f) * scale;
        handle.DrawRect(new UIBox2(start - padding, start + size + padding), LabelBackground);
        handle.DrawString(_font, start, label, scale, Color.White);
    }

    /// <summary>
    /// The nearest station beacon to a position on the crawler's grid.
    /// </summary>
    private string GetLocationName(EntityUid crawlerUid, Vector2 position)
    {
        var name = Loc.GetString("ks-vent-outlet-unnamed");
        if (!_entityManager.TryGetComponent(_entityManager.GetComponent<TransformComponent>(crawlerUid).GridUid, out NavMapComponent? navMapComponent))
            return name;

        var best = float.PositiveInfinity;
        foreach (var beacon in navMapComponent.Beacons.Values)
        {
            var distance = (beacon.Position - position).LengthSquared();
            if (distance >= best)
                continue;

            best = distance;
            name = beacon.Text;
        }

        return name;
    }
}
