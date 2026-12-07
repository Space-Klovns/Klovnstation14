using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    private sealed class GroupRow
    {
        internal readonly BoxContainer Root = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        internal readonly LineEdit Id = new();
        internal readonly OptionButton Template = new();
        internal readonly LineEdit Weight = new();
        internal readonly LineEdit Minimum = new();
        internal readonly Label Description = new();
        internal readonly BoxContainer BindingRows = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        internal readonly Button SyncBindings = new();
        internal readonly Dictionary<string, KsProcgenEntityPicker> Bindings = new(StringComparer.Ordinal);
    }

    private readonly List<GroupRow> _groupRows = new();
    private Dictionary<string, KsProcgenThemeAssemblyChoice> _assemblyChoices = new(StringComparer.Ordinal);

    private KsProcgenEntityPicker? _activeEntityPicker;

    private void TrackEntityPicker(KsProcgenEntityPicker picker)
    {
        picker.BrowserOpened += () =>
        {
            _activeEntityPicker?.CloseBrowser();
            _activeEntityPicker = picker;
        };
        picker.BrowserClosed += () =>
        {
            if (ReferenceEquals(_activeEntityPicker, picker)) _activeEntityPicker = null;
        };
    }

    private void InitializeGroupControls()
    {
        GroupExplanation.SetMessage(Loc.GetString("ks-procgen-theme-group-help"));
        GroupActivities.OnTextChanged += _ => UpdateButtons();
        CustomGroups.OnToggled += _ => { UpdateGroupVisibility(); UpdateButtons(); };
        AddGroup.OnPressed += _ =>
        {
            if (_groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups || _assemblyChoices.Count == 0) return;
            var ordinal = 1;
            while (_groupRows.Any(row => row.Id.Text == "Group" + ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            var template = _assemblyChoices.ContainsKey("KsProcgenOfficeWorkstationAssembly")
                ? "KsProcgenOfficeWorkstationAssembly" : _assemblyChoices.Keys.First();
            AddGroupRow(new() { Id = "Group" + ordinal.ToString(CultureInfo.InvariantCulture), Assembly = template });
            UpdateButtons();
        };
    }

    private void WriteGroupValues(KsProcgenThemeFurnishingValues values, KsProcgenThemeAssemblyChoice[]? choices)
    {
        if (choices != null) _nativeAssemblyChoices = choices;
        CustomGroups.Pressed = values.Enabled;
        GroupActivities.Text = string.Join(", ", values.ActivityTags);
        foreach (var row in _groupRows) { _choices.Remove(row.Template); GroupRows.RemoveChild(row.Root); }
        _groupRows.Clear();
        WriteAssemblyValues(values.Assemblies);
        WriteArrangementValues(values);
        foreach (var group in values.Groups) AddGroupRow(group);
        UpdateGroupVisibility();
    }

    private void AddGroupRow(KsProcgenThemeGroupValues values)
    {
        var row = new GroupRow();
        row.Id.Text = values.Id; row.Weight.Text = Number(values.Weight);
        row.Minimum.Text = values.MinimumCount.ToString(CultureInfo.InvariantCulture);
        Fill(row.Template, _assemblyChoices.Keys.ToArray(), values.Assembly);
        void Field(string key, Control control)
        {
            row.Root.AddChild(new Label { Text = Loc.GetString(key) });
            row.Root.AddChild(control);
        }
        Field("ks-procgen-theme-group-id", row.Id);
        Field("ks-procgen-theme-group-template", row.Template);
        row.Root.AddChild(row.Description);
        Field("ks-procgen-theme-group-weight", row.Weight);
        Field("ks-procgen-theme-group-minimum", row.Minimum);
        row.Root.AddChild(row.BindingRows);
        row.SyncBindings.Text = Loc.GetString("ks-procgen-theme-group-sync-bindings");
        row.Root.AddChild(row.SyncBindings);
        row.SyncBindings.OnPressed += _ =>
        {
            var previous = row.Bindings.ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.Ordinal);
            WriteGroupBindings(row, previous, preserveUnknown: false);
            UpdateButtons();
        };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-group-remove") };
        row.Root.AddChild(remove); GroupRows.AddChild(row.Root); _groupRows.Add(row);
        WriteGroupBindings(row, values.Bindings, preserveUnknown: true);
        row.Id.OnTextChanged += _ => UpdateButtons();
        row.Weight.OnTextChanged += _ => UpdateButtons();
        row.Minimum.OnTextChanged += _ => UpdateButtons();
        row.Template.OnItemSelected += args =>
        {
            var previous = row.Bindings.ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.Ordinal);
            row.Template.SelectId(args.Id);
            WriteGroupBindings(row, previous, preserveUnknown: false);
            UpdateButtons();
        };
        remove.OnPressed += _ =>
        {
            _groupRows.Remove(row); _choices.Remove(row.Template); GroupRows.RemoveChild(row.Root); UpdateButtons();
        };
    }

    private void WriteGroupBindings(GroupRow row, IReadOnlyDictionary<string, string> values, bool preserveUnknown)
    {
        var choice = _assemblyChoices.GetValueOrDefault(Selected(row.Template));
        UpdateGroupMetadata(row, choice);
        foreach (var child in row.BindingRows.Children.ToArray()) row.BindingRows.RemoveChild(child);
        row.Bindings.Clear();
        var names = (choice?.Bindings ?? []).AsEnumerable();
        if (preserveUnknown) names = names.Concat(values.Keys);
        foreach (var binding in names.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal))
        {
            row.BindingRows.AddChild(new Label { Text = Loc.GetString("ks-procgen-theme-group-binding", ("name", binding)) });
            var input = new KsProcgenEntityPicker { Text = values.GetValueOrDefault(binding) ?? string.Empty };
            row.BindingRows.AddChild(input); row.Bindings.Add(binding, input);
            TrackEntityPicker(input);
            input.Changed += UpdateButtons;
        }
    }

    private void UpdateGroupMetadata(GroupRow row, KsProcgenThemeAssemblyChoice? choice)
    {
        row.SyncBindings.Disabled = choice == null;
        row.Description.Text = Loc.GetString(choice == null ? "ks-procgen-theme-group-metadata-unavailable" : "ks-procgen-theme-group-metadata",
            ("members", choice?.Members ?? 0), ("variants", choice?.Variants ?? 0));
    }

    private KsProcgenThemeFurnishingValues ReadGroupValues() => new()
    {
        Enabled = CustomGroups.Pressed,
        Arrangements = ReadArrangementValues(), Assemblies = ReadAssemblyValues(),
        ActivityTags = GroupActivities.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
        Groups = _groupRows.Select(row => new KsProcgenThemeGroupValues
        {
            Id = row.Id.Text, Assembly = Selected(row.Template), Weight = Float(row.Weight.Text), MinimumCount = Integer(row.Minimum.Text),
            Bindings = row.Bindings.ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.Ordinal),
        }).ToList(),
    };

    private bool GroupFieldsValid(KsProcgenThemeEditorValues values)
    {
        var valid = values.Furnishings.ValidFields();
        GroupValidation.Visible = !valid;
        GroupValidation.SetMessage(Loc.GetString("ks-procgen-theme-group-invalid"));
        AddAssembly.Disabled = _assemblyForms.Count >= KsProcgenThemeAssemblyValues.MaximumAssemblies || _groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups;
        AddArrangement.Disabled = _arrangementRows.Count >= KsProcgenThemeFurnishingValues.MaximumArrangements || _groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups;
        AddGroup.Disabled = _groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups || _assemblyChoices.Count == 0;
        return valid;
    }

    private void UpdateGroupVisibility()
    {
        GroupEditor.Visible = CustomGroups.Pressed;
        Entities.Disabled = CustomGroups.Pressed;
    }
}
