using Content.Client.Pinpointer.UI;
using Content.Client.Resources;
using Content.Client.UserInterface;
using Content.Shared._KS14.Bulkheads;
using Content.Shared.Doors.Components;
using Robust.Client.ResourceManagement;
using Robust.Client.Timing;
using Robust.Client.UserInterface;
using Robust.Shared.Map;
using System.Linq;

namespace Content.Client._KS14.Bulkheads;

public sealed partial class KsBulkheadBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IClientGameTiming _timing = default!;
    [Dependency] private IResourceCache _resources = default!;

    private static readonly Color OpenColor = Color.FromHex("#65EF86");
    private static readonly Color ClosedColor = Color.FromHex("#FF6666");

    private KsBulkheadWindow? _window;
    private BuiPredictionState? _prediction;
    private KsBulkheadUiState _state = new([]);
    private readonly HashSet<NetEntity> _pending = [];

    protected override void Open()
    {
        base.Open();
        _prediction = new BuiPredictionState(this, _timing);
        _window = this.CreateWindow<KsBulkheadWindow>();
        _window.Map.TrackedEntitySelectedAction += OnSelected;
        Update();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not KsBulkheadUiState bulkheads)
            return;

        _state = bulkheads;
        _pending.Clear();
        if (_prediction == null)
            return;

        foreach (var message in _prediction.MessagesToReplay())
        {
            if (message is KsBulkheadToggleMessage toggle)
                _pending.Add(toggle.Target);
        }
    }

    public override void Update()
    {
        base.Update();
        if (_window == null)
            return;

        var map = _window.Map;
        var grid = EntMan.GetComponent<TransformComponent>(Owner).GridUid;
        if (map.MapUid != grid)
        {
            map.MapUid = grid;
            map.ForceNavMapUpdate();
        }

        map.TrackedEntities.Clear();
        if (grid is not { } uid)
            return;

        var stable = _resources.GetTexture("/Textures/Interface/NavMap/beveled_square.png");
        var moving = _resources.GetTexture("/Textures/Interface/NavMap/beveled_circle.png");

        foreach (var group in _state.Groups)
        {
            var predicted = !group.Moving && group.Markers.Exists(marker => _pending.Contains(marker.Id));
            foreach (var marker in group.Markers)
            {
                var open = predicted && marker.State != DoorState.Welded ? group.OpenOnToggle : marker.IsOpen;
                var transitioning = marker.State is DoorState.Opening or DoorState.Closing or DoorState.Emagging
                    || predicted && open != marker.IsOpen;
                map.TrackedEntities.Add(marker.Id, new NavMapBlip(new EntityCoordinates(uid, marker.Position),
                    transitioning ? moving : stable, open ? OpenColor : ClosedColor, false, true));
            }
        }
    }

    private void OnSelected(NetEntity? selection)
    {
        if (selection is not { } target || _prediction == null)
            return;

        var group = _state.Groups.FirstOrDefault(group => group.Markers.Exists(marker => marker.Id == target));
        if (group == null || group.Moving || group.Markers.Exists(marker => _pending.Contains(marker.Id)))
            return;

        _prediction.SendMessage(new KsBulkheadToggleMessage(target));
        _pending.Add(target);
        Update();
    }
}
