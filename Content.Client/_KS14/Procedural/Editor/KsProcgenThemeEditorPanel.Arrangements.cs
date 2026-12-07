using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    private sealed class ArrangementRow
    {
        internal int SchemaVersion = 1;
        internal readonly BoxContainer Root = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
        internal readonly LineEdit Id = new();
        internal readonly KsProcgenEntityPicker Support = new();
        internal readonly KsProcgenEntityPicker Device = new();
        internal readonly KsProcgenEntityPicker Seat = new();
        internal readonly LineEdit Count = new();
        internal readonly CheckBox Vault = new();
        internal readonly CheckBox Include = new();
        internal readonly CheckBox Surface = new();
        internal readonly CheckBox Open = new();
        internal readonly CheckBox Corner = new();
        internal readonly CheckBox FaceDevice = new();
        internal readonly CheckBox UseSeat = new();
        internal readonly CheckBox NoSeats = new();
        internal readonly CheckBox Standing = new();
    }

    private readonly List<ArrangementRow> _arrangementRows = new();
    private KsProcgenThemeAssemblyChoice[] _nativeAssemblyChoices = [];

    private void InitializeArrangementControls()
    {
        ArrangementExplanation.SetMessage(Loc.GetString("ks-procgen-theme-arrangement-help"));
        AddArrangement.OnPressed += _ =>
        {
            if (_arrangementRows.Count >= KsProcgenThemeFurnishingValues.MaximumArrangements ||
                _groupRows.Count >= KsProcgenThemeFurnishingValues.MaximumGroups) return;
            var ordinal = 1;
            string name;
            do { name = "Arrangement" + ordinal.ToString(CultureInfo.InvariantCulture); ordinal++; }
            while (_assemblyChoices.ContainsKey(name));
            AddArrangementRow(new() { Id = name });
            RebuildAssemblyChoices();
            var group = name + "Group";
            while (_groupRows.Any(row => row.Id.Text == group)) group += "X";
            AddGroupRow(new() { Id = group, Assembly = name });
            UpdateButtons();
        };
    }

    private void WriteArrangementValues(KsProcgenThemeFurnishingValues values)
    {
        foreach (var row in _arrangementRows) ArrangementRows.RemoveChild(row.Root);
        _arrangementRows.Clear();
        foreach (var arrangement in values.Arrangements) AddArrangementRow(arrangement);
        RebuildAssemblyChoices();
    }

    private void AddArrangementRow(KsProcgenThemeArrangementValues values)
    {
        var row = new ArrangementRow { SchemaVersion = values.SchemaVersion };
        row.Id.Text = values.Id; row.Support.Text = values.SupportEntity; row.Device.Text = values.DeviceEntity;
        row.Seat.Text = values.SeatEntity; row.Count.Text = values.SeatCount.ToString(CultureInfo.InvariantCulture);
        row.Vault.Pressed = values.VaultRequired; row.Include.Pressed = values.IncludeDevice; row.Surface.Pressed = values.OnSurface;
        row.Open.Pressed = values.FaceOpenSpace; row.Corner.Pressed = values.PreferCorner; row.FaceDevice.Pressed = values.SeatsFaceDevice;
        row.UseSeat.Pressed = values.UseAssociatedSeat; row.NoSeats.Pressed = values.AllowNoSeats; row.Standing.Pressed = values.AllowStandingDevice;
        void Changed() { RebuildAssemblyChoices(); UpdateButtons(); }
        void Field(string key, LineEdit input)
        {
            row.Root.AddChild(new Label { Text = Loc.GetString(key) }); row.Root.AddChild(input);
            input.OnTextChanged += _ => Changed();
        }
        void EntityField(string key, KsProcgenEntityPicker input)
        {
            row.Root.AddChild(new Label { Text = Loc.GetString(key) }); row.Root.AddChild(input);
            TrackEntityPicker(input);
            input.Changed += Changed;
        }
        void Flag(string key, CheckBox input)
        {
            input.Text = Loc.GetString(key); row.Root.AddChild(input); input.OnToggled += _ => Changed();
        }
        Field("ks-procgen-theme-arrangement-id", row.Id);
        EntityField("ks-procgen-theme-arrangement-support", row.Support);
        Flag("ks-procgen-theme-arrangement-vault", row.Vault);
        Flag("ks-procgen-theme-arrangement-corner", row.Corner);
        Flag("ks-procgen-theme-arrangement-device", row.Include);
        EntityField("ks-procgen-theme-arrangement-device-id", row.Device);
        Flag("ks-procgen-theme-arrangement-surface", row.Surface);
        Flag("ks-procgen-theme-arrangement-open", row.Open);
        EntityField("ks-procgen-theme-arrangement-seat-id", row.Seat);
        Field("ks-procgen-theme-arrangement-seats", row.Count);
        Flag("ks-procgen-theme-arrangement-face-device", row.FaceDevice);
        Flag("ks-procgen-theme-arrangement-use-seat", row.UseSeat);
        Flag("ks-procgen-theme-arrangement-no-seats", row.NoSeats);
        Flag("ks-procgen-theme-arrangement-standing", row.Standing);
        var remove = new Button { Text = Loc.GetString("ks-procgen-theme-arrangement-remove") };
        remove.OnPressed += _ =>
        {
            _arrangementRows.Remove(row); ArrangementRows.RemoveChild(row.Root); Changed();
        };
        row.Root.AddChild(remove); ArrangementRows.AddChild(row.Root); _arrangementRows.Add(row);
    }

    private List<KsProcgenThemeArrangementValues> ReadArrangementValues() => _arrangementRows.Select(row => new KsProcgenThemeArrangementValues
    {
        SchemaVersion = row.SchemaVersion, Id = row.Id.Text, SupportEntity = row.Support.Text, VaultRequired = row.Vault.Pressed,
        IncludeDevice = row.Include.Pressed, DeviceEntity = row.Device.Text, OnSurface = row.Surface.Pressed, FaceOpenSpace = row.Open.Pressed,
        PreferCorner = row.Corner.Pressed, SeatCount = Integer(row.Count.Text), SeatEntity = row.Seat.Text,
        SeatsFaceDevice = row.FaceDevice.Pressed, UseAssociatedSeat = row.UseSeat.Pressed, AllowNoSeats = row.NoSeats.Pressed,
        AllowStandingDevice = row.Standing.Pressed,
    }).ToList();

    private void RebuildAssemblyChoices()
    {
        _assemblyChoices = _nativeAssemblyChoices.ToDictionary(choice => choice.Id, StringComparer.Ordinal);
        foreach (var arrangement in ReadArrangementValues())
            if (arrangement.ValidFields()) _assemblyChoices[arrangement.Id] = arrangement.Choice();
        foreach (var assembly in ReadAssemblyValues())
            if (assembly.ValidFields()) _assemblyChoices[assembly.Id] = assembly.Choice();
        foreach (var group in _groupRows)
        {
            var selected = Selected(group.Template);
            Fill(group.Template, _assemblyChoices.Keys.ToArray(), selected);
            UpdateGroupMetadata(group, _assemblyChoices.GetValueOrDefault(selected));
        }
    }
}
