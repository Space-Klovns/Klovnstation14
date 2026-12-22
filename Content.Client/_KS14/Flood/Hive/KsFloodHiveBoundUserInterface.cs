using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Flood.Hive;

public sealed partial class KsFloodHiveBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IEntityManager _entities = default!;
    private KsFloodHiveWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<KsFloodHiveWindow>();
        _window.SetForm(_entities.GetComponent<KsFloodFormComponent>(Owner).Form);
        _window.Submitted += text => SendMessage(new KsFloodDirectiveMessage(text));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is KsFloodReportMessage report)
            _window?.ShowReport(report);
    }
}
