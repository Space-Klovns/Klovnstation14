using Content.Shared.Atmos.Monitor;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Atmos.Monitor.UI.Widgets;

public sealed partial class SensorInfo
{
    private RichTextLabel? _ksFumesLabel;

    /// <summary>
    ///     One line under the gases for all reagent vapor together, which an alarm can tell is there but not name.
    /// </summary>
    private void KsUpdateFumes(AtmosSensorData data)
    {
        if (_ksFumesLabel == null)
        {
            _ksFumesLabel = new RichTextLabel();
            GasContainer.AddChild(_ksFumesLabel);
        }

        _ksFumesLabel.SetMessage(Loc.GetString("ks-air-alarm-fumes-line",
            ("amount", $"{data.KsVaporMoles:0.####}"),
            ("percentage", $"{100f * data.KsVaporFraction:0.##}")));
    }
}
