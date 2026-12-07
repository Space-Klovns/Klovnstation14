using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    private readonly KsProcgenAssemblyDetailSelection _assemblyDetailSelection = new();
    private readonly List<KsProcgenAssemblyForm> _assemblyForms = new();

    private void InitializeAssemblyControls()
    {
        AssemblyExplanation.SetMessage(Loc.GetString("ks-procgen-theme-assembly-help"));
        AddAssembly.OnPressed += _ =>
        {
            if (_assemblyForms.Count >= KsProcgenThemeAssemblyValues.MaximumAssemblies ||
                _groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups) return;
            var ordinal = 1;
            string name;
            do { name = "Assembly" + ordinal.ToString(CultureInfo.InvariantCulture); ordinal++; }
            while (_assemblyChoices.ContainsKey(name));
            AddAssemblyForm(new() { Id = name });
            RebuildAssemblyChoices();
            var group = name + "Group";
            while (_groupRows.Any(row => row.Id.Text == group)) group += "X";
            AddGroupRow(new() { Id = group, Assembly = name }); UpdateButtons();
        };
    }

    private void WriteAssemblyValues(List<KsProcgenThemeAssemblyValues> values)
    {
        AssemblyRows.RemoveAllChildren(); _assemblyForms.Clear();
        foreach (var value in values) AddAssemblyForm(value);
    }

    private void AddAssemblyForm(KsProcgenThemeAssemblyValues values)
    {
        var form = new KsProcgenAssemblyForm(values, TrackEntityPicker, _assemblyDetailSelection);
        _assemblyForms.Add(form); AssemblyRows.AddChild(form);
        void Changed() { RebuildAssemblyChoices(); UpdateButtons(); }
        form.Changed += Changed;
        form.RemoveRequested += () => { _assemblyForms.Remove(form); AssemblyRows.RemoveChild(form); Changed(); };
    }

    private List<KsProcgenThemeAssemblyValues> ReadAssemblyValues() => _assemblyForms.Select(form => form.Read()).ToList();
}
