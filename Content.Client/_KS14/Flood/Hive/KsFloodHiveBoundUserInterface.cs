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

        _window.Submitted += text => SendPredictedMessage(new KsFloodDirectiveMessage(text));
        Update();
    }

    public override void Update()
    {
        base.Update();
        if (EntMan.TryGetComponent<KsFloodHiveStatusComponent>(Owner, out var statusComponent) &&
            statusComponent.Report is { } report)
            _window?.ShowReport(report);
    }
}
