using System.Linq;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable]
public sealed class KsProcgenSceneAuthoringValues
{
    public int Width = 8;
    public int Height = 8;
    public int Seed = 17;
    public bool CustomShape;
    public bool EncloseShape;
    public string Mask = string.Empty;
    public KsProcgenThemeConnectionValues Connections = new();

    public KsProcgenSceneAuthoringValues Copy() => new()
    {
        Width = Width, Height = Height, Seed = Seed, CustomShape = CustomShape, EncloseShape = EncloseShape,
        Mask = Mask, Connections = Connections?.Copy()!,
    };

    public static KsProcgenSceneAuthoringValues Capture(KsProcgenThemeSceneRequest request)
    {
        var selected = request.ShapeCells.ToHashSet();
        var rows = new List<string>();
        if (request.CustomShape)
            for (var y = request.Height - 1; y >= 0; y--)
                rows.Add(new string(Enumerable.Range(0, request.Width).Select(x => selected.Contains(new Vector2i(x, y)) ? '#' : '.').ToArray()));
        return new() { Width = request.Width, Height = request.Height, Seed = request.Seed,
            CustomShape = request.CustomShape, EncloseShape = request.EncloseShape,
            Mask = string.Join("\n", rows), Connections = request.Connections.Copy() };
    }

    public bool TryBuild(out KsProcgenRequest? request, out KsProcgenIssue? issue)
    {
        request = null;
        issue = new("InvalidEditorProjectShape", "A bounded exact mask and entrance contract are required.");
        if (Width is < 1 or > 64 || Height is < 1 or > 64 || Mask == null || Mask.Length > 4160 || Connections == null) return false;
        var intent = new KsProcgenThemeSceneRequest
            { Width = Width, Height = Height, Seed = Seed, CustomShape = CustomShape, EncloseShape = EncloseShape };
        if (CustomShape)
        {
            var rows = Mask.Split('\n');
            if (rows.Length != Height || rows.Any(row => row.Length != Width || row.Any(character => character is not ('#' or '.')))) return false;
            for (var row = 0; row < Height; row++)
            for (var x = 0; x < Width; x++) if (rows[row][x] == '#') intent.ShapeCells.Add(new(x, Height - 1 - row));
        }
        else if (Mask.Length != 0) return false;
        if (!KsProcgenThemeSceneShape.TryBuild(intent, out var shape, out issue) || !Connections.TryBuild(out var domain, out issue)) return false;
        request = new() { RequestId = "SavedThemeRoom", Mode = KsProcgenMode.Procedural,
            ConnectivityPolicy = KsProcgenConnectivityPolicy.PerIsland, Seed = Seed, Shape = shape!, EntranceDomain = domain };
        return true;
    }
}

/// <summary>Form provenance beside a normal authored project; never native verification authority.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenEditorProjectValues
{
    public int SchemaVersion = 1;
    public KsProcgenThemeEditorValues Theme = new();
    public KsProcgenSceneAuthoringValues Scene = new();
    public KsProcgenElectricalBaseOrigin ElectricalBaseOrigin;
    public KsProcgenEditorProjectValues Copy() => new()
    {
        SchemaVersion = SchemaVersion, Theme = Theme?.Copy()!, Scene = Scene?.Copy()!, ElectricalBaseOrigin = ElectricalBaseOrigin,
    };
}
