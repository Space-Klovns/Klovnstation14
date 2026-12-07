using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural.Editor;

/// <summary>Bounded generation intent only, with no host, preservation or publication authority.</summary>
public static class KsProcgenThemeSceneShape
{
    public static bool TryBuild(KsProcgenThemeSceneRequest request, out KsProcgenShapeSpec? shape, out KsProcgenIssue? issue)
    {
        shape = null; issue = null;
        if (request.Width is < 1 or > 64 || request.Height is < 1 or > 64)
        { issue = new("SceneDimensionsOutOfRange", "Generation bounds must be between one and sixty-four tiles."); return false; }
        if (request.ShapeCells == null || request.ShapeCells.Count > 4096 ||
            !request.CustomShape && request.ShapeCells.Count != 0)
        { issue = new("InvalidSceneShape", "The shape intent is inconsistent or exceeds its cell allowance."); return false; }
        if (!request.CustomShape)
        {
            shape = new() { AddRectangles = new() { new() { Min = Vector2i.Zero, Max = new(request.Width, request.Height) } } };
            if (request.EncloseShape)
                AddEnvelope(shape, Enumerable.Range(0, request.Width).SelectMany(x =>
                    Enumerable.Range(0, request.Height).Select(y => new Vector2i(x, y))));
            return true;
        }
        if (request.ShapeCells.Count == 0 || request.ShapeCells.Any(cell => cell.X < 0 || cell.X >= request.Width || cell.Y < 0 || cell.Y >= request.Height) ||
            request.ShapeCells.Distinct().Count() != request.ShapeCells.Count)
        { issue = new("InvalidSceneShape", "An explicit mask must contain unique in-bounds cells and cannot be empty."); return false; }
        shape = new() { Cells = request.ShapeCells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToList() };
        if (request.EncloseShape)
            AddEnvelope(shape, shape.Cells);
        return true;
    }

    private static void AddEnvelope(KsProcgenShapeSpec shape, IEnumerable<Vector2i> cells)
    {
        var target = cells.ToHashSet();
        var envelope = new HashSet<Vector2i>();
        foreach (var cell in target)
        for (var x = -1; x <= 1; x++)
        for (var y = -1; y <= 1; y++)
        {
            var neighbor = cell + new Vector2i(x, y);
            if (!target.Contains(neighbor))
                envelope.Add(neighbor);
        }
        shape.EnvelopeCells = KsProcgenGeometry.SortCells(envelope).ToList();
    }
}
