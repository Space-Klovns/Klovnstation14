using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Content.Client.Gameplay;
using Content.Shared._KS14.CCVar;
using Robust.Client;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._KS14.ClientBench;

/// <summary>
///     The client benchmark, off unless <see cref="KsCCVars.ClientBenchEnabled"/> is set. In each scene it measures frame
///         times standing and walking with nothing else running, then the engine profiler's breakdown, then the cost of
///         each overlay. Results go to <c>/ks_client_bench</c> in user data; then the client closes.
/// </summary>
public sealed partial class KsClientBenchSystem : EntitySystem
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IConsoleHost _consoleHost = default!;
    [Dependency] private IGameController _gameController = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private ProfManager _profManager = default!;

    private static readonly ResPath OutputDirectory = new("/ks_client_bench");
    private static readonly TimeSpan WalkTurnTime = TimeSpan.FromSeconds(0.75);

    /// <summary>
    ///     2^7 markers, enough for 127 overlays.
    /// </summary>
    private const int MarkerDepth = 7;

    private readonly Queue<Step> _steps = new();
    private readonly List<float> _frameTimes = new(1 << 18);
    private readonly StringBuilder _summary = new();

    private bool _enabled;
    private Step? _step;
    private TimeSpan _stepEnd;
    private ProfSampler _allocSampler;
    private uint _startTick;
    private KsClientBenchProfile? _profile;
    private BoundKeyFunction? _walkKey;

    private sealed record Step(string Name, float Seconds, bool Walk = false, Action? Start = null, Action? End = null, bool Timed = false);

    public override void Initialize()
    {
        base.Initialize();

        _enabled = _configurationManager.GetCVar(KsCCVars.ClientBenchEnabled);
        if (!_enabled)
            return;

        var phaseSeconds = _configurationManager.GetCVar(KsCCVars.ClientBenchPhaseSeconds);
        var traceSeconds = _configurationManager.GetCVar(KsCCVars.ClientBenchTraceSeconds);
        var mobs = _configurationManager.GetCVar(KsCCVars.ClientBenchMobs);
        var first = true;

        foreach (var scene in _configurationManager.GetCVar(KsCCVars.ClientBenchScenes).Split(','))
        {
            _steps.Enqueue(new Step($"{scene} setup", 3f, Start: () => _consoleHost.ExecuteCommand($"ksclientbenchscene {scene} {mobs}")));
            _steps.Enqueue(new Step($"{scene} warmup", first ? _configurationManager.GetCVar(KsCCVars.ClientBenchWarmupSeconds) : 15f, Walk: true));
            _steps.Enqueue(new Step($"{scene} picture", 2f, Start: () => TakePicture(scene)));
            _steps.Enqueue(new Step($"{scene} idle", phaseSeconds, Timed: true));
            _steps.Enqueue(new Step($"{scene} walk", phaseSeconds, Walk: true, Timed: true));
            _steps.Enqueue(new Step($"{scene} profile",
                phaseSeconds,
                Walk: true,
                Start: StartProfile,
                End: () => EndProfile(scene)));
            AddOverlaySteps(scene, phaseSeconds / 2f);

            if (traceSeconds > 0f)
                _steps.Enqueue(new Step($"{scene} trace", traceSeconds, Walk: true));

            first = false;
        }

        _steps.Enqueue(new Step("done", 1f, Start: Finish));
        _summary.AppendLine("phase\tframes\tfps\tmean_ms\tp50_ms\tp95_ms\tp99_ms\tmax_ms\talloc_bytes_per_frame\talloc_mb_per_s\tticks\twindow");
    }

    public override void FrameUpdate(float frameTime)
    {
        if (!_enabled || _stateManager.CurrentState is not GameplayState || _playerManager.LocalEntity == null)
            return;

        var now = _gameTiming.RealTime;
        if (_step is { } step)
        {
            if (step.Timed)
                _frameTimes.Add((float)_gameTiming.RealFrameTime.TotalSeconds);

            _profile?.Read(_profManager);
            UpdateWalk(step.Walk, now);

            if (now < _stepEnd)
                return;

            if (step.Timed)
                WriteTimes(step);

            step.End?.Invoke();
        }

        if (!_steps.TryDequeue(out _step))
        {
            _enabled = false;
            _gameController.Shutdown("Client benchmark finished");
            return;
        }

        Log.Info($"KsClientBench phase: {_step.Name}");
        _step.Start?.Invoke();
        _stepEnd = _gameTiming.RealTime + TimeSpan.FromSeconds(_step.Seconds);
        _frameTimes.Clear();
        _startTick = _gameTiming.CurTick.Value;
        _allocSampler = ProfSampler.StartNew();
    }

    #region Player

    private void UpdateWalk(bool walk, TimeSpan now)
    {
        BoundKeyFunction? key = null;
        if (walk)
            key = (long)(now / WalkTurnTime) % 2 == 0 ? EngineKeyFunctions.MoveRight : EngineKeyFunctions.MoveLeft;

        if (key == _walkKey)
            return;

        if (_walkKey is { } oldKey)
            SetKey(oldKey, BoundKeyState.Up);

        if (key is { } newKey)
            SetKey(newKey, BoundKeyState.Down);

        _walkKey = key;
    }

    private void SetKey(BoundKeyFunction key, BoundKeyState state)
    {
        if (_playerManager.LocalEntity is not { } playerUid)
            return;

        var message = new ClientFullInputCmdMessage(_gameTiming.CurTick,
            _gameTiming.TickFraction,
            _inputManager.NetworkBindMap.KeyFunctionID(key))
        {
            State = state,
            Coordinates = new EntityCoordinates(playerUid, default),
        };
        _inputSystem.HandleInputCommand(_playerManager.LocalSession, key, message);
    }

    #endregion

    #region Measuring

    private void StartProfile()
    {
        _configurationManager.SetCVar(CVars.ProfEnabled, true);
        _profile = new KsClientBenchProfile();
        _profile.Start(_profManager);
    }

    private void EndProfile(string scene)
    {
        _configurationManager.SetCVar(CVars.ProfEnabled, false);
        if (_profile is not { } profile)
            return;

        _profile = null;
        var builder = new StringBuilder();
        builder.AppendLine("path\tcalls_per_frame\tus_per_call\tus_per_frame\tbytes_per_frame\tnumber_per_call");
        WriteNode(builder, profile.Root, "", profile.Frames);
        WriteFile($"{scene}.profile.tsv", builder);
        Log.Info($"KsClientBench profiled {profile.Frames} frames, lost {profile.LostFrames}");
    }

    private void WriteNode(StringBuilder builder, KsClientBenchProfile.Node node, string path, int frames)
    {
        foreach (var (stringId, child) in node.Children.OrderByDescending(pair => pair.Value.Seconds))
        {
            var childPath = $"{path}/{_profManager.GetString(stringId)}";
            builder.AppendLine($"{childPath}\t{Format((double)child.Count / frames, "F4")}\t{Format(child.Seconds * 1e6 / child.Count, "F2")}\t{Format(child.Seconds * 1e6 / frames, "F2")}\t{Format((double)child.Alloc / frames, "F0")}\t{Format((double)child.Number / child.Count, "F2")}");
            WriteNode(builder, child, childPath, frames);
        }
    }

    /// <summary>
    ///     Numbers the overlays apart in the order they are drawn in already, and puts a marker after each.
    /// </summary>
    private void AddOverlaySteps(string scene, float seconds)
    {
        var recorder = new KsClientBenchMarkerOverlay.Recorder();
        var markers = new List<KsClientBenchMarkerOverlay>();
        var oldIndices = new List<(Overlay Overlay, int? ZIndex)>();
        var startFrame = 0u;

        void Start()
        {
            KsClientBenchMarkerOverlay.Create(markers, MarkerDepth);
            var overlays = _overlayManager.AllOverlays
                .Where(overlay => (overlay.Space & KsClientBenchMarkerOverlay.MarkedSpaces) != 0
                    && (overlay.Space & OverlaySpace.WorldSpaceEntities) == 0)
                .Take(markers.Count - 1)
                .ToList();

            for (var i = 0; i <= overlays.Count; i++)
            {
                markers[i].Record = recorder;
                markers[i].ZIndex = i * 2;
                if (i == 0)
                    continue;

                var overlay = overlays[i - 1];
                oldIndices.Add((overlay, overlay.ZIndex));
                overlay.ZIndex = i * 2 - 1;
                markers[i].Measured = overlay;
            }

            // Adding an overlay sorts them, so all of the indices have to be set by now.
            for (var i = 0; i <= overlays.Count; i++)
            {
                _overlayManager.AddOverlay(markers[i]);
            }

            startFrame = _gameTiming.CurFrame;
        }

        void End()
        {
            var frames = _gameTiming.CurFrame - startFrame;
            foreach (var (overlay, zIndex) in oldIndices)
            {
                overlay.ZIndex = zIndex;
            }

            foreach (var marker in markers)
            {
                _overlayManager.RemoveOverlay(marker);
            }

            var builder = new StringBuilder();
            builder.AppendLine("overlay\tspace\tdraws_per_frame\tus_per_frame\tbytes_per_frame");
            foreach (var ((overlay, space), sample) in recorder.Samples.OrderByDescending(pair => pair.Value.Seconds))
            {
                builder.AppendLine($"{overlay.GetType().Name}\t{space}\t{Format((double)sample.Count / frames, "F3")}\t{Format(sample.Seconds * 1e6 / frames, "F2")}\t{Format((double)sample.Alloc / frames, "F0")}");
            }

            WriteFile($"{scene}.overlays.tsv", builder);
        }

        _steps.Enqueue(new Step($"{scene} overlays", seconds, Walk: true, Start: Start, End: End));
    }

    #endregion

    #region Output

    private void WriteTimes(Step step)
    {
        var alloc = _allocSampler.ElapsedAlloc;
        var ticks = _gameTiming.CurTick.Value - _startTick;
        var count = _frameTimes.Count;
        double total = 0;
        foreach (var time in _frameTimes)
        {
            total += time;
        }

        _frameTimes.Sort();

        float Percentile(double fraction) => _frameTimes[(int)((count - 1) * fraction)] * 1000f;

        _summary.AppendLine($"{step.Name}\t{count}\t{Format(count / total, "F1")}\t{Format(total * 1000 / count, "F4")}\t{Format(Percentile(0.5), "F4")}\t{Format(Percentile(0.95), "F4")}\t{Format(Percentile(0.99), "F4")}\t{Format(Percentile(1), "F2")}\t{Format((double)alloc / count, "F0")}\t{Format(alloc / total / 1e6, "F2")}\t{ticks}\t{_clyde.ScreenSize.X}x{_clyde.ScreenSize.Y}");
    }

    private void Finish()
    {
        WriteFile("summary.tsv", _summary);
    }

    /// <summary>
    ///     Always with a decimal point, whatever culture the client runs in.
    /// </summary>
    private static string Format(double number, string format)
    {
        return number.ToString(format, CultureInfo.InvariantCulture);
    }

    private void WriteFile(string name, StringBuilder contents)
    {
        _resourceManager.UserData.CreateDir(OutputDirectory);
        using var writer = _resourceManager.UserData.OpenWriteText(OutputDirectory / name);
        writer.Write(contents.ToString());
    }

    private void TakePicture(string scene)
    {
        _clyde.Screenshot(ScreenshotType.Final, image => SavePicture(image, scene));
    }

    private void SavePicture<T>(Image<T> image, string scene) where T : unmanaged, IPixel<T>
    {
        _resourceManager.UserData.CreateDir(OutputDirectory);
        using var file = _resourceManager.UserData.Open(OutputDirectory / $"{scene}.png", FileMode.Create, FileAccess.Write, FileShare.None);
        image.SaveAsPng(file);
    }

    #endregion
}
