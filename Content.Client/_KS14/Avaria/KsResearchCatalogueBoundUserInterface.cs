using Content.Client.UserInterface;
using Robust.Client.Timing;
using Content.Shared._KS14.Avaria;
using Content.Shared._KS14.Research.Components;
using Robust.Client.UserInterface.CustomControls;
using Content.Shared.Research.Prototypes;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Avaria;

public sealed partial class KsResearchCatalogueBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IClientGameTiming _timing = default!;
    private BuiPredictionState? _prediction;
    private KsResearchCatalogueState? _state;
    private DefaultWindow? _window;
    private Label? _balance;
    private BoxContainer? _entries;

    protected override void Open()
    {
        base.Open();
        _prediction = new BuiPredictionState(this, _timing);
        _window = this.CreateWindow<DefaultWindow>();
        _window.Title = Loc.GetString("ks-research-catalogue-title");
        _window.SetSize = new(550, 600);
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        _window.Contents.AddChild(root);
        _balance = new Label();
        root.AddChild(_balance);
        var server = new Button { Text = Loc.GetString("ks-research-catalogue-server") };
        server.OnPressed += _ => SendPredictedMessage(new ConsoleServerSelectionMessage());
        root.AddChild(server);
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        root.AddChild(scroll);
        _entries = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4, HorizontalExpand = true };
        scroll.AddChild(_entries);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not KsResearchCatalogueState catalogue || _prediction == null) return;
        _state = new KsResearchCatalogueState(catalogue.Points, catalogue.Connected, new(catalogue.Technologies));
        foreach (var message in _prediction.MessagesToReplay())
            Replay(message);
        Draw();
    }

    private void Replay(BoundUserInterfaceMessage message)
    {
        if (message is not KsResearchPurchaseMessage purchase || _state == null ||
            !_state.Technologies.Contains(purchase.Technology) || !_prototypes.TryIndex(purchase.Technology, out var tech) || tech.Cost > _state.Points)
            return;
        _state.Points -= tech.Cost;
        _state.Technologies.Remove(purchase.Technology);
    }

    private void Draw()
    {
        if (_state is not { } catalogue || _entries == null || _balance == null) return;
        _balance.Text = catalogue.Connected ? Loc.GetString("ks-research-catalogue-points", ("points", catalogue.Points)) : Loc.GetString("ks-research-catalogue-disconnected");
        _entries.RemoveAllChildren();
        var technologies = new List<TechnologyPrototype>();
        foreach (var id in catalogue.Technologies)
            if (_prototypes.TryIndex(id, out var tech)) technologies.Add(tech);
        technologies.Sort((a, b) => string.Compare(Loc.GetString(a.Name), Loc.GetString(b.Name), StringComparison.CurrentCulture));
        foreach (var tech in technologies)
        {
            var button = new Button { Text = Loc.GetString("ks-research-catalogue-entry", ("name", Loc.GetString(tech.Name)), ("cost", tech.Cost)), Disabled = tech.Cost > catalogue.Points };
            button.OnPressed += _ =>
            {
                var message = new KsResearchPurchaseMessage(tech.ID);
                _prediction!.SendMessage(message);
                Replay(message);
                Draw();
            };
            _entries.AddChild(button);
        }
    }
}
