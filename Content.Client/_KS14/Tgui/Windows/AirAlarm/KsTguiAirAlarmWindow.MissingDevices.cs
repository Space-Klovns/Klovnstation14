using System.Linq;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared.Atmos.Monitor.Components;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Windows.AirAlarm;

/// <summary>
///     Takes a device's section out once the alarm stops listing it. Not at once: when its device list changes, the alarm
///         forgets every device and lists each again as it answers, so the sections of those still linked would flicker and
///         lose a number being typed.
/// </summary>
public sealed partial class KsTguiAirAlarmWindow
{
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    ///     When the section of each device the alarm no longer lists goes, by address.
    /// </summary>
    private readonly Dictionary<string, TimeSpan> _missingDevices = new();

    /// <summary>
    ///     How long an unlisted device keeps its section, which has to cover the linked ones answering again.
    /// </summary>
    public TimeSpan MissingDeviceGrace { get; set; } = TimeSpan.FromSeconds(2);

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_missingDevices.Count == 0)
            return;

        foreach (var (address, removalTime) in _missingDevices)
        {
            if (_gameTiming.CurTime < removalTime || Sections(address).Any(IsBeingEdited))
                continue;

            RemoveDevice(address);
            _missingDevices.Remove(address);
        }
    }

    private void TrackMissingDevices(AirAlarmUIState state)
    {
        var listed = state.DeviceData.Select(device => device.Item1).ToHashSet();

        foreach (var address in _vents.Keys.Concat(_scrubbers.Keys).Concat(_sensors.Keys))
        {
            if (listed.Contains(address))
                _missingDevices.Remove(address);
            else
                _missingDevices.TryAdd(address, _gameTiming.CurTime + MissingDeviceGrace);
        }
    }

    private void RemoveDevice(string address)
    {
        foreach (var section in Sections(address).ToList())
            section.Orphan();

        _vents.Remove(address);
        _scrubbers.Remove(address);
        _sensors.Remove(address);
        RefreshEmptyNotices();
    }

    private IEnumerable<Control> Sections(string address)
    {
        if (_vents.TryGetValue(address, out var vent))
            yield return vent;

        if (_scrubbers.TryGetValue(address, out var scrubber))
            yield return scrubber;

        if (_sensors.TryGetValue(address, out var sensor))
            yield return sensor;
    }

    private static bool IsBeingEdited(Control control)
    {
        return control is KsTguiNumberInput { IsEditing: true } or KsTguiNumberInput { IsDragging: true }
               || control.Children.Any(IsBeingEdited);
    }
}
