using Content.Client.UserInterface;
using Content.Shared._KS14.Avaria;
using Content.Shared.Localizations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Avaria;

public sealed partial class KsAvariaRelayBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ContentLocalizationManager _localization = default!;
    private DefaultWindow? _window;
    private Label? _status;
    private Label? _request;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("ks-avaria-relay-title");
        _window.SetSize = new(450, 180);
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 10 };
        _window.Contents.AddChild(root);
        _status = new Label();
        _request = new Label();
        root.AddChild(_status);
        root.AddChild(_request);
        root.AddChild(new Label { Text = Loc.GetString("ks-avaria-relay-instructions") });
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not KsAvariaRelayUiState relay || _status == null || _request == null)
            return;
        _status.Text = relay.Complete ? Loc.GetString("ks-avaria-relay-complete") :
            relay.Failed ? Loc.GetString("ks-avaria-relay-failed") :
            relay.Active ? Loc.GetString("ks-avaria-relay-progress", ("delivered", relay.Delivered), ("required", relay.Required)) :
            Loc.GetString("ks-avaria-relay-inactive");
        _request.Text = relay.Active && relay.Requested is { } requested && _prototypes.TryIndex(requested, out var prototype)
            ? Loc.GetString("ks-avaria-relay-request", ("item", _localization.GetLocalizedPrototypeName(prototype))) : string.Empty;
    }
}
