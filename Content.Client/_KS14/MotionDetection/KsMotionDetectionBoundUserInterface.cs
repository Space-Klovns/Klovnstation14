using Content.Client.Pinpointer.UI;
using Content.Client.Resources;
using Content.Client.UserInterface;
using Content.Shared._KS14.MotionDetection;
using Robust.Client.ResourceManagement;
using Robust.Client.Timing;
using Robust.Client.UserInterface;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using System.Linq;

namespace Content.Client._KS14.MotionDetection;

public sealed partial class KsMotionDetectionBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IClientGameTiming _timing = default!;
    [Dependency] private IResourceCache _resources = default!;

    private static readonly Color ActiveColor = Color.FromHex("#65EF86");
    private static readonly Color InactiveColor = Color.FromHex("#a09f9f");
    private static readonly Color DetectionColor = Color.FromHex("#FF6666");

    private KsMotionDetectionWindow? _window;
    private BuiPredictionState? _prediction;
    private KsMotionDetectionUiState _state = new([]);
    private readonly Dictionary<NetEntity, bool> _pending = new();

    protected override void Open()
    {
        base.Open();
        _prediction = new BuiPredictionState(this, _timing);
        _window = this.CreateWindow<KsMotionDetectionWindow>();
        _window.Map.TrackedEntitySelectedAction += OnSelected;
        Update();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not KsMotionDetectionUiState detectors)
            return;

        _state = detectors;
        _pending.Clear();
        if (_prediction == null)
            return;

        foreach (var message in _prediction.MessagesToReplay())
        {
            if (message is KsMotionDetectorToggleMessage toggle)
                _pending[toggle.Target] = toggle.Enabled;
        }
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is KsMotionDetectionSoundMessage sound && _window is { IsOpen: true })
            EntMan.System<SharedAudioSystem>().PlayGlobal(sound.Sound, Filter.Local(), recordReplay: false);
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
        var detecting = _resources.GetTexture("/Textures/Interface/NavMap/beveled_circle.png");
        foreach (var marker in _state.Detectors)
        {
            var enabled = _pending.GetValueOrDefault(marker.Id, marker.Enabled);
            var isDetecting = enabled && marker.Detecting && !_pending.ContainsKey(marker.Id);
            var color = isDetecting ? DetectionColor : enabled ? ActiveColor : InactiveColor;
            map.TrackedEntities.Add(marker.Id, new NavMapBlip(new EntityCoordinates(uid, marker.Position),
                isDetecting ? detecting : stable, color, false, true));
        }
    }

    private void OnSelected(NetEntity? selection)
    {
        if (selection is not { } target || _prediction == null)
            return;

        var marker = _state.Detectors.FirstOrDefault(detector => detector.Id == target);
        if (marker.Id != target)
            return;

        var enabled = !_pending.GetValueOrDefault(target, marker.Enabled);
        _prediction.SendMessage(new KsMotionDetectorToggleMessage(target, enabled));
        _pending[target] = enabled;
        Update();
    }
}
