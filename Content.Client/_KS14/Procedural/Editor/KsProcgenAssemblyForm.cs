using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.Client._KS14.Procedural.Editor;

/// <summary>Embeddable relational assembly form; alternatives always own complete separate cores.</summary>
public sealed partial class KsProcgenAssemblyForm : BoxContainer
{
    private readonly LineEdit _id = new();
    private readonly BoxContainer _cores = new() { Orientation = LayoutOrientation.Vertical };
    private readonly List<CoreRow> _coreRows = new();
    private readonly Button _addCore = new();
    private readonly Action<KsProcgenEntityPicker> _trackPicker;
    private readonly int _schemaVersion;
    private readonly KsProcgenAssemblyDetailSelection _detailSelection;
    public event Action? Changed;
    public event Action? RemoveRequested;

    private sealed class CoreRow
    {
        internal readonly BoxContainer Root = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 4 };
        internal readonly LineEdit Id = new();
        internal readonly LineEdit Anchor = new();
        internal readonly BoxContainer Members = new() { Orientation = LayoutOrientation.Vertical };
        internal readonly BoxContainer Relations = new() { Orientation = LayoutOrientation.Vertical };
        internal readonly List<Func<KsProcgenThemeAssemblyMemberValues>> ReadMembers = new();
        internal readonly List<Func<KsProcgenThemeAssemblyRelationValues>> ReadRelations = new();
        internal readonly Button AddMember = new();
        internal readonly Button AddRelation = new();
    }

    public KsProcgenAssemblyForm(KsProcgenThemeAssemblyValues values, Action<KsProcgenEntityPicker> trackPicker,
        KsProcgenAssemblyDetailSelection detailSelection)
    {
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 6;
        _schemaVersion = values.SchemaVersion;
        _trackPicker = trackPicker;
        _detailSelection = detailSelection;
        _id.Text = values.Id;
        Field(this, "id", _id);
        AddChild(_cores);
        foreach (var core in values.Cores) AddCore(core);
        _addCore.Text = Loc.GetString("ks-procgen-theme-assembly-add-core");
        AddChild(_addCore);
        _addCore.OnPressed += _ =>
        {
            if (_coreRows.Count >= KsProcgenThemeAssemblyValues.MaximumCores) return;
            var ordinal = 1;
            while (_coreRows.Any(row => row.Id.Text == "Alternative" + ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            // Copy the complete current base as an explicit editable alternative, never an overlay.
            var copy = ReadCore(_coreRows[0]).Copy();
            copy.Id = "Alternative" + ordinal.ToString(CultureInfo.InvariantCulture);
            AddCore(copy); Notify();
        };
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-assembly-remove") };
        remove.OnPressed += _ => RemoveRequested?.Invoke();
        AddChild(remove);
        RefreshLimits();
    }

    public KsProcgenThemeAssemblyValues Read() => new()
    {
        SchemaVersion = _schemaVersion, Id = _id.Text, Cores = _coreRows.Select(ReadCore).ToList(),
    };

    private static KsProcgenThemeAssemblyCoreValues ReadCore(CoreRow row) => new()
    {
        Id = row.Id.Text, Anchor = row.Anchor.Text,
        Members = row.ReadMembers.Select(read => read()).ToList(), Relations = row.ReadRelations.Select(read => read()).ToList(),
    };

    private void AddCore(KsProcgenThemeAssemblyCoreValues values)
    {
        var row = new CoreRow();
        row.Id.Text = values.Id; row.Anchor.Text = values.Anchor;
        Field(row.Root, "core-id", row.Id);
        row.Id.Editable = _coreRows.Count != 0;
        Field(row.Root, "anchor", row.Anchor);
        row.Root.AddChild(row.Members); row.Root.AddChild(row.Relations);
        _coreRows.Add(row); _cores.AddChild(row.Root);
        foreach (var member in values.Members) AddMember(row, member);
        foreach (var relation in values.Relations) AddRelation(row, relation);
        row.AddMember.Text = Loc.GetString("ks-procgen-theme-assembly-add-member");
        row.AddRelation.Text = Loc.GetString("ks-procgen-theme-assembly-add-relation");
        row.Root.AddChild(row.AddMember); row.Root.AddChild(row.AddRelation);
        row.AddMember.OnPressed += _ =>
        {
            if (row.ReadMembers.Count >= KsProcgenThemeAssemblyCoreValues.MaximumMembers) return;
            var ordinal = 1;
            while (row.ReadMembers.Any(read => read().Id == "Member" + ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            AddMember(row, new() { Id = "Member" + ordinal.ToString(CultureInfo.InvariantCulture) }, expanded: true); Notify();
        };
        row.AddRelation.OnPressed += _ =>
        {
            if (row.ReadRelations.Count >= KsProcgenThemeAssemblyCoreValues.MaximumRelations) return;
            var ordinal = 1;
            while (row.ReadRelations.Any(read => read().Id == "Relation" + ordinal.ToString(CultureInfo.InvariantCulture))) ordinal++;
            AddRelation(row, new() { Id = "Relation" + ordinal.ToString(CultureInfo.InvariantCulture), Subject = row.Anchor.Text }, expanded: true); Notify();
        };
        if (_coreRows.Count > 1)
        {
            var remove = new Button { Text = Loc.GetString("ks-procgen-theme-assembly-remove-core") };
            row.Root.AddChild(remove);
            remove.OnPressed += _ => { _coreRows.Remove(row); _cores.RemoveChild(row.Root); Notify(); };
        }
    }

    private void Notify() { _detailSelection.Refresh(); RefreshLimits(); Changed?.Invoke(); }
    private void RefreshLimits()
    {
        _addCore.Disabled = _coreRows.Count >= KsProcgenThemeAssemblyValues.MaximumCores;
        foreach (var row in _coreRows)
        {
            row.AddMember.Disabled = row.ReadMembers.Count >= KsProcgenThemeAssemblyCoreValues.MaximumMembers;
            row.AddRelation.Disabled = row.ReadRelations.Count >= KsProcgenThemeAssemblyCoreValues.MaximumRelations;
        }
    }

    private void Field(BoxContainer parent, string key, Control input)
    {
        parent.AddChild(new Label { Text = Loc.GetString("ks-procgen-theme-assembly-" + key) }); parent.AddChild(input);
        if (input is LineEdit edit) edit.OnTextChanged += _ => Notify();
    }
    private LineEdit TextField(BoxContainer parent, string key, string value)
    {
        var input = new LineEdit { Text = value }; Field(parent, key, input); return input;
    }
    private LineEdit NumberField(BoxContainer parent, string key, int value, IReadOnlyDictionary<string, string> numericText)
        => TextField(parent, key, numericText.GetValueOrDefault(key) ?? value.ToString(CultureInfo.InvariantCulture));
    private CheckBox Flag(BoxContainer parent, string key, bool value)
    {
        var input = new CheckBox { Text = Loc.GetString("ks-procgen-theme-assembly-" + key), Pressed = value };
        parent.AddChild(input); input.OnToggled += _ => Notify(); return input;
    }
    private OptionButton Choice<T>(BoxContainer parent, string key, T selected) where T : struct, Enum
    {
        var input = new OptionButton();
        foreach (var value in Enum.GetValues<T>())
            input.AddItem(Loc.GetString("ks-procgen-theme-enum-" + value.ToString().ToLowerInvariant()), id: Convert.ToInt32(value));
        input.SelectId(Convert.ToInt32(selected)); Field(parent, key, input);
        input.OnItemSelected += args => { input.SelectId(args.Id); Notify(); }; return input;
    }
    private static T Selected<T>(OptionButton input) where T : struct, Enum => (T) Enum.ToObject(typeof(T), input.SelectedId);
    private static int Integer(LineEdit input) => int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : int.MinValue;
}
