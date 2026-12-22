using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Flood.Hive;

/// <summary>
/// Connects the hive window to the form that opened it.
/// </summary>
public sealed partial class KsFloodHiveBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private KsFloodHiveWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<KsFloodHiveWindow>();
        if (EntMan.TryGetComponent<KsFloodFormComponent>(Owner, out var formComponent))
            _window.SetForm((Owner, formComponent));

        _window.Submitted += text => SendMessage(new KsFloodDirectiveMessage(text));
        // Asked from here, as a report sent before this window exists would be lost.
        SendMessage(new KsFloodReportRequestMessage());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is KsFloodReportMessage report)
            _window?.ShowReport(report);
    }
}
