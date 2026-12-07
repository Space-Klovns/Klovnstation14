using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    private sealed record EntranceRow(BoxContainer Root, LineEdit Id, LineEdit Cells, OptionButton Inward, Button Remove);
    private sealed record ConnectionRow(BoxContainer Root, LineEdit Id, LineEdit Pattern, LineEdit Weight, CheckBox Exact, Button Remove);
    private readonly List<EntranceRow> _entranceRows = new();
    private readonly List<ConnectionRow> _connectionRows = new();

    private void InitializeConnectionControls()
    {
        ConnectionsHelp.SetMessage(Loc.GetString("ks-procgen-theme-connections-help"));
        CustomConnections.OnToggled += _ => { ConnectionsEditor.Visible = CustomConnections.Pressed; UpdateButtons(); };
        AddEntrance.OnPressed += _ =>
        {
            if (_entranceRows.Count >= KsProcgenThemeConnectionValues.MaximumPorts) return;
            var ordinal = 1;
            while (_entranceRows.Any(row => row.Id.Text == ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            AddEntranceRow(new() { Id = ordinal.ToString(CultureInfo.InvariantCulture) }); UpdateButtons();
        };
        AddConnectionAlternative.OnPressed += _ =>
        {
            if (_connectionRows.Count >= KsProcgenThemeConnectionValues.MaximumAlternatives) return;
            var ordinal = 1;
            while (_connectionRows.Any(row => row.Id.Text == "Configuration" + ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            AddConnectionRow(new() { Id = "Configuration" + ordinal.ToString(CultureInfo.InvariantCulture), Pattern = string.Join("-", _entranceRows.Select(row => row.Id.Text)) }); UpdateButtons();
        };
        ValidateConnections.OnPressed += _ => RequestScene(KsProcgenThemeSceneAction.ValidateConnections);
    }

    private void WriteConnections(KsProcgenThemeConnectionValues values)
    {
        EntranceRows.RemoveAllChildren(); ConnectionRows.RemoveAllChildren(); _entranceRows.Clear(); _connectionRows.Clear();
        CustomConnections.Pressed = values.Enabled; ConnectionsEditor.Visible = values.Enabled;
        foreach (var port in values.Ports) AddEntranceRow(port);
        foreach (var alternative in values.Alternatives) AddConnectionRow(alternative);
    }

    private void AddEntranceRow(KsProcgenThemeEntranceValues values)
    {
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var id = ConnectionField(root, "port", values.Id);
        var cells = ConnectionField(root, "thresholds", values.Thresholds);
        var inward = new OptionButton();
        foreach (var direction in new[] { "north", "east", "south", "west" })
            inward.AddItem(Loc.GetString("ks-procgen-theme-connections-" + direction));
        inward.SelectId(values.Inward);
        root.AddChild(new Label { Text = Loc.GetString("ks-procgen-theme-connections-inward") }); root.AddChild(inward);
        inward.OnItemSelected += args => { inward.SelectId(args.Id); UpdateButtons(); };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-connections-remove-port") }; root.AddChild(remove);
        var row = new EntranceRow(root, id, cells, inward, remove);
        _entranceRows.Add(row); EntranceRows.AddChild(root);
        remove.OnPressed += _ => { _entranceRows.Remove(row); EntranceRows.RemoveChild(root); UpdateButtons(); };
    }

    private void AddConnectionRow(KsProcgenThemeConnectionAlternative values)
    {
        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var id = ConnectionField(root, "configuration", values.Id);
        var pattern = ConnectionField(root, "pattern", values.Pattern);
        var weight = ConnectionField(root, "weight", Number(values.Weight));
        var exact = new CheckBox { Text = Loc.GetString("ks-procgen-theme-connections-exact"), Pressed = values.Exact }; root.AddChild(exact);
        exact.OnToggled += _ => UpdateButtons();
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-connections-remove-alternative") }; root.AddChild(remove);
        var row = new ConnectionRow(root, id, pattern, weight, exact, remove);
        _connectionRows.Add(row); ConnectionRows.AddChild(root);
        remove.OnPressed += _ => { _connectionRows.Remove(row); ConnectionRows.RemoveChild(root); UpdateButtons(); };
    }

    private LineEdit ConnectionField(BoxContainer root, string key, string text)
    {
        root.AddChild(new Label { Text = Loc.GetString("ks-procgen-theme-connections-" + key) });
        var input = new LineEdit { Text = text }; root.AddChild(input); input.OnTextChanged += _ => UpdateButtons(); return input;
    }

    private KsProcgenThemeConnectionValues ReadConnections() => new()
    {
        Enabled = CustomConnections.Pressed,
        Ports = _entranceRows.Select(row => new KsProcgenThemeEntranceValues { Id = row.Id.Text, Thresholds = row.Cells.Text, Inward = row.Inward.SelectedId }).ToList(),
        Alternatives = _connectionRows.Select(row => new KsProcgenThemeConnectionAlternative
        {
            Id = row.Id.Text, Pattern = row.Pattern.Text, Weight = Float(row.Weight.Text), Exact = row.Exact.Pressed,
        }).ToList(),
    };

    private void UpdateConnectionButtons(bool locked, bool dimensions, int width, int height)
    {
        CustomConnections.Disabled = locked;
        AddEntrance.Disabled = locked || _entranceRows.Count >= KsProcgenThemeConnectionValues.MaximumPorts;
        AddConnectionAlternative.Disabled = locked || _connectionRows.Count >= KsProcgenThemeConnectionValues.MaximumAlternatives;
        ValidateConnections.Disabled = locked || !CustomConnections.Pressed || !dimensions || !SceneShapeValid(width, height);
        foreach (var row in _entranceRows)
        { row.Id.Editable = row.Cells.Editable = !locked; row.Inward.Disabled = row.Remove.Disabled = locked; }
        foreach (var row in _connectionRows)
        { row.Id.Editable = row.Pattern.Editable = row.Weight.Editable = !locked; row.Exact.Disabled = row.Remove.Disabled = locked; }
    }
}
