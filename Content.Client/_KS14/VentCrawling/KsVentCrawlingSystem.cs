using System.Numerics;
using Content.Client._KS14.Graphics;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.VentCrawling;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;

namespace Content.Client._KS14.VentCrawling;

/// <summary>
/// Takes the clicks of a player who is in the pipes on the map that <see cref="KsVentOverlay"/> draws.
/// </summary>
public sealed partial class KsVentCrawlingSystem : KsSharedVentCrawlingSystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SystemCollectionHookManager _hookManager = default!;

    /// <summary>
    /// How near to a marker counts as on it, in pixels before UI scaling.
    /// </summary>
    private const float PickRadius = 20f;

    /// <summary>
    /// How far markers of outlets that are out of view are kept from the edge of it, in pixels before UI scaling.
    /// </summary>
    private const float EdgeMargin = 28f;

    /// <summary>
    /// How many outlets that are out of view are marked at the edge. More would only cover each other.
    /// </summary>
    private const int MaxEdgeMarkers = 8;

    /// <summary>
    /// How far back a click on their own dot still counts, as a click aimed at a moving dot lands behind it.
    /// </summary>
    private static readonly TimeSpan AimLag = TimeSpan.FromSeconds(0.3);

    private const int AimSamples = 6;

    /// <summary>
    /// An outlet as it is drawn and clicked.
    /// </summary>
    public readonly record struct Marker(int Outlet, Vector2 Position, float Distance, bool AtEdge);

    public override void Initialize()
    {
        base.Initialize();
        _hookManager.HookAction(dependencies =>
        {
            var overlay = new KsVentOverlay();
            dependencies.InjectDependencies(overlay, oneOff: true);
            _overlayManager.AddOverlay(overlay);
        });
        CommandBinds.Builder
            .Bind(EngineKeyFunctions.Use, new PointerInputCmdHandler(OnUse, outsidePrediction: true))
            .Register<KsVentCrawlingSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<KsVentCrawlingSystem>();
        _overlayManager.KsRemoveAndDisposeOverlay<KsVentOverlay>();
    }

    /// <summary>
    /// The local player, if they are in the pipes and have been sent the map of them.
    /// </summary>
    public bool TryGetLocalCrawler(out Entity<KsVentCrawlingComponent, KsVentMapComponent> entity)
    {
        entity = default;
        if (_playerManager.LocalEntity is not { } uid || !CrawlingQuery.TryComp(uid, out var crawlingComponent) ||
            !MapQuery.TryComp(uid, out var mapComponent) || mapComponent.Topology.Edges.Length == 0 ||
            !HolderQuery.HasComp(Transform(uid).ParentUid))
            return false;

        entity = (uid, crawlingComponent, mapComponent);
        return true;
    }

    /// <summary>
    /// Turns positions on the crawler's grid into positions on the screen.
    /// </summary>
    public Matrix3x2 GetGridToScreen(EntityUid crawlerUid, IViewportControl viewport)
        => TransformSystem.GetWorldMatrix(Transform(Transform(crawlerUid).ParentUid).ParentUid) * viewport.GetWorldToScreenMatrix();

    /// <summary>
    /// Where each outlet is marked. The nearest of those out of view are marked at the edge, towards where they are, as
    /// the next outlet can be further away than a player sees.
    /// </summary>
    public List<Marker> GetMarkers(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, Control viewport, Matrix3x2 gridToScreen)
    {
        var view = (UIBox2)viewport.GlobalPixelRect;
        var margin = EdgeMargin * viewport.UIScale;
        var topology = entity.Comp2.Topology;
        var position = topology.GetPosition(GetLocation((entity, entity.Comp1, entity.Comp2), out _));

        var inView = new List<Marker>();
        var atEdge = new List<Marker>();
        for (var i = 0; i < entity.Comp2.Outlets.Count; i++)
        {
            var outletPosition = topology.GetPosition(entity.Comp2.Outlets[i].Vertex);
            var screenPosition = Vector2.Transform(outletPosition, gridToScreen);
            var distance = (outletPosition - position).Length();
            if (view.Contains(screenPosition))
            {
                inView.Add(new Marker(i, screenPosition, distance, false));
                continue;
            }

            var offset = screenPosition - view.Center;
            var scale = Math.Min((view.Width / 2f - margin) / Math.Max(Math.Abs(offset.X), 1f),
                (view.Height / 2f - margin) / Math.Max(Math.Abs(offset.Y), 1f));
            atEdge.Add(new Marker(i, view.Center + offset * Math.Min(scale, 1f), distance, true));
        }

        atEdge.Sort((first, second) => first.Distance.CompareTo(second.Distance));
        inView.AddRange(atEdge.GetRange(0, Math.Min(atEdge.Count, MaxEdgeMarkers)));
        return inView;
    }

    /// <summary>
    /// The marker nearest to a position on the screen, if it is on one.
    /// </summary>
    public static Marker? Pick(List<Marker> markers, Vector2 screenPosition, float uiScale)
    {
        Marker? picked = null;
        var best = PickRadius * uiScale;
        foreach (var marker in markers)
        {
            var distance = (marker.Position - screenPosition).Length();
            if (distance >= best)
                continue;

            best = distance;
            picked = marker;
        }

        return picked;
    }

    /// <summary>
    /// The text beside an outlet on the map.
    /// </summary>
    public LocId GetOutletLabel(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, int outlet)
    {
        if (!entity.Comp2.Outlets[outlet].Open)
            return "ks-vent-outlet-shut";

        return TryGetOutletHere(entity, out var here) && here == outlet ? "ks-vent-outlet-here" : "ks-vent-outlet";
    }

    private bool IsOnSelf(Entity<KsVentCrawlingComponent, KsVentMapComponent> entity, Vector2 cursor, Matrix3x2 gridToScreen, float radius)
    {
        for (var i = 0; i <= AimSamples; i++)
        {
            var location = GetLocation(entity, GameTiming.CurTime - AimLag * i / AimSamples, out _);
            if ((Vector2.Transform(entity.Comp2.Topology.GetPosition(location), gridToScreen) - cursor).Length() <= radius)
                return true;
        }

        return false;
    }

    private bool OnUse(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        // A click that was not taken is queued, and replayed whenever the client predicts its tick again. Something else
        // may be under the cursor by then, and a predictive event must not be raised from a replay.
        if (_inputSystem.Predicted || !TryGetLocalCrawler(out var entity) || _eyeManager.MainViewport is not Control control)
            return false;

        var gridToScreen = GetGridToScreen(entity, _eyeManager.MainViewport);
        var cursor = args.ScreenCoordinates.Position;
        if (Pick(GetMarkers(entity, control, gridToScreen), cursor, control.UIScale) is { } marker)
        {
            if (TryGetOutletHere(entity, out var here) && here == marker.Outlet)
                RaisePredictiveEvent(new KsVentLeaveEvent());
            else
                RaisePredictiveEvent(new KsVentChooseOutletEvent(entity.Comp2.Revision, marker.Outlet));

            return true;
        }

        GetLocation(entity, out var resting);
        if (resting || !IsOnSelf(entity, cursor, gridToScreen, PickRadius * control.UIScale))
            return false;

        RaisePredictiveEvent(new KsVentStopEvent());
        return true;
    }
}
