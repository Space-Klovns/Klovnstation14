using System.Numerics;
using Content.Client._KS14.Flood.Forms;
using Content.Client._KS14.Flood.Labels;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Map;

namespace Content.Client._KS14.Flood.Biomass;

/// <summary>
/// Draws growth countdowns for the Flood and ghosts.
/// The countdown follows the server deadline, so it needs no per-second network updates.
/// </summary>
public sealed partial class KsFloodGrowthTimerOverlay : KsFloodLabelOverlay
{
    /// <summary>
    /// Shown while a countdown is held.
    /// </summary>
    public const string HeldTimer = "II";

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsFloodGrowthSystem _growthSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    private readonly Dictionary<int, string> _labels = new();

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        Visible.Clear();
        if (args.ViewportControl == null || args.Viewport.Eye == null || args.MapId == MapId.Nullspace ||
            _playerManager.LocalEntity is not { } viewerUid || !_formSystem.CanSeeHiveInfo(viewerUid))
            return false;

        var matrix = args.ViewportControl.GetWorldToScreenMatrix();
        var query = _entityManager.EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out var growthComponent))
        {
            // A predicted placement has no server deadline yet.
            if (growthComponent.NextSpawn == TimeSpan.Zero)
                continue;

            var point = _transformSystem.GetMapCoordinates(uid);
            if (point.MapId != args.MapId || !args.WorldBounds.Contains(point.Position))
                continue;

            var position = Vector2.Transform(point.Position, matrix);
            if (growthComponent.Hold != KsFloodSpawnHold.None)
            {
                Visible.Add((position, HeldTimer, Color.Orange));
                continue;
            }

            var seconds = _growthSystem.GetSecondsLeft((uid, growthComponent));
            if (!_labels.TryGetValue(seconds, out var label))
                _labels[seconds] = label = seconds.ToString();

            Visible.Add((position, label, growthComponent.Warned ? Color.Yellow : Color.LightGreen));
        }

        return Visible.Count > 0;
    }
}
