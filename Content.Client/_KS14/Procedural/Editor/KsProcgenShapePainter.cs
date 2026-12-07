using System.Linq;
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client._KS14.Procedural.Editor;

/// <summary>Exact-cell shape input, not a map preview or an assertion of usable generated space.</summary>
public sealed class KsProcgenShapePainter : Control
{
    private readonly HashSet<Vector2i> _cells = new();
    private bool _painting;
    private bool _editable = true;
    public bool Editable
    {
        get => _editable;
        set { _editable = value; if (!value) StopPainting(); }
    }
    private bool _paintValue;
    private Vector2i? _last;
    public int Columns { get; private set; } = 8;
    public int Rows { get; private set; } = 8;
    public int Count => _cells.Count;
    public event Action? Changed;

    public KsProcgenShapePainter()
    {
        MinHeight = 256; HorizontalExpand = true;
        MouseFilter = MouseFilterMode.Stop;
        Fill();
    }

    public List<Vector2i> CopyCells() => _cells.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToList();

    public bool TrySetMask(int width, int height, IEnumerable<Vector2i> cells)
    {
        var copy = cells.Take(4097).ToArray();
        if (width is < 1 or > 64 || height is < 1 or > 64 || copy.Length > 4096 ||
            copy.Any(cell => cell.X < 0 || cell.X >= width || cell.Y < 0 || cell.Y >= height) || copy.Distinct().Count() != copy.Length) return false;
        StopPainting(); Columns = width; Rows = height; _cells.Clear(); _cells.UnionWith(copy); Changed?.Invoke(); return true;
    }

    public void ResizeMask(int width, int height)
    {
        if (width is < 1 or > 64 || height is < 1 or > 64) return;
        StopPainting(); Columns = width; Rows = height;
        _cells.RemoveWhere(cell => cell.X >= width || cell.Y >= height);
        Changed?.Invoke();
    }

    public void Fill()
    {
        StopPainting(); _cells.Clear();
        for (var y = 0; y < Rows; y++)
        for (var x = 0; x < Columns; x++) _cells.Add(new(x, y));
        Changed?.Invoke();
    }

    public void ClearMask() { StopPainting(); _cells.Clear(); Changed?.Invoke(); }

    private float CellPixels => MathF.Min(PixelSize.X / (float) Columns, PixelSize.Y / (float) Rows);

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);
        var step = CellPixels;
        if (step <= 0) return;
        for (var y = 0; y < Rows; y++)
        for (var x = 0; x < Columns; x++)
        {
            var box = UIBox2.FromDimensions(new Vector2(x * step, (Rows - 1 - y) * step), new Vector2(step));
            handle.DrawRect(box, _cells.Contains(new(x, y)) ? new Color(0.2f, 0.65f, 0.8f) : new Color(0.1f, 0.12f, 0.15f));
            handle.DrawRect(box, new Color(0.25f, 0.28f, 0.3f), filled: false);
        }
    }

    private bool TryCell(Vector2 position, out Vector2i cell)
    {
        cell = default;
        var step = CellPixels;
        if (step <= 0) return false;
        var pixels = position * UIScale;
        var x = (int) MathF.Floor(pixels.X / step);
        var row = (int) MathF.Floor(pixels.Y / step);
        if (x < 0 || x >= Columns || row < 0 || row >= Rows) return false;
        cell = new(x, Rows - 1 - row); return true;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (!Editable || args.Function != EngineKeyFunctions.UIClick || !TryCell(args.RelativePosition, out var cell)) return;
        _painting = true; _paintValue = !_cells.Contains(cell); _last = null;
        Paint(cell); args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_painting && TryCell(args.RelativePosition, out var cell)) Paint(cell);
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function == EngineKeyFunctions.UIClick) StopPainting();
    }

    protected override void MouseExited() { base.MouseExited(); StopPainting(); }
    protected override void ExitedTree() { base.ExitedTree(); StopPainting(); }
    private void StopPainting() { _painting = false; _last = null; }

    private void Paint(Vector2i cell)
    {
        if (_last == cell) return;
        var cursor = _last ?? cell;
        var changed = SetCell(cursor);
        // Fill skipped mouse samples with a cardinal stroke, never diagonal-only brush gaps.
        while (cursor.X != cell.X) { cursor = new(cursor.X + Math.Sign(cell.X - cursor.X), cursor.Y); changed |= SetCell(cursor); }
        while (cursor.Y != cell.Y) { cursor = new(cursor.X, cursor.Y + Math.Sign(cell.Y - cursor.Y)); changed |= SetCell(cursor); }
        _last = cell;
        if (changed) Changed?.Invoke();
    }

    private bool SetCell(Vector2i cell) => _paintValue ? _cells.Add(cell) : _cells.Remove(cell);
}
