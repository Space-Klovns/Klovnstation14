using System.Linq;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     What the player ticked in <see cref="KsTguiSellHatchWindow"/>, and what a sale of it is: the ticked set, the rows
///         a ticked row above takes along, the items a sale sends, and what the armed Sell selected was armed for. No
///         controls: the window shows it.
/// </summary>
public sealed class KsSellHatchSelection
{
    private readonly HashSet<EntityUid> _ticked = new();
    private List<EntityUid> _armedSale = new();

    public IReadOnlySet<EntityUid> Ticked => _ticked;

    public void Tick(EntityUid uid, bool isTicked)
    {
        if (isTicked)
            _ticked.Add(uid);
        else
            _ticked.Remove(uid);
    }

    public void Clear()
    {
        _ticked.Clear();
    }

    public void TickAll(IEnumerable<KsTguiSellHatchRowModel> rows)
    {
        _ticked.Clear();
        foreach (var row in rows)
        {
            _ticked.Add(row.Uid);
        }
    }

    /// <summary>
    ///     Forgets a row that is no longer listed.
    /// </summary>
    public void Forget(EntityUid uid)
    {
        _ticked.Remove(uid);
    }

    /// <summary>
    ///     The rows a row in <see cref="Ticked"/> above them, the bag they are in, sells along: every row under a ticked
    ///         one, at any depth. One pass, as a container's row comes before its contents'.
    /// </summary>
    public HashSet<EntityUid> CoveredBy(IReadOnlyList<KsTguiSellHatchRowModel> rows)
    {
        var covered = new HashSet<EntityUid>();
        foreach (var row in rows)
        {
            if (row.ParentRowUid is { } parentUid && (_ticked.Contains(parentUid) || covered.Contains(parentUid)))
                covered.Add(row.Uid);
        }

        return covered;
    }

    /// <summary>
    ///     The rows the player ticked, and those a ticked row above takes along (<paramref name="covered"/>).
    /// </summary>
    public List<KsTguiSellHatchRowModel> SelectedRows(IReadOnlyList<KsTguiSellHatchRowModel> rows, HashSet<EntityUid> covered)
    {
        var selected = new List<KsTguiSellHatchRowModel>();
        foreach (var row in rows)
        {
            if (_ticked.Contains(row.Uid) || covered.Contains(row.Uid))
                selected.Add(row);
        }

        return selected;
    }

    /// <summary>
    ///     The ticked rows that no ticked row above takes along: a bag is sent alone and sells with everything in it, so
    ///         a full bag stays one item of the message, however much loot it holds.
    /// </summary>
    public List<EntityUid> SaleUids(IReadOnlyList<KsTguiSellHatchRowModel> rows)
    {
        var covered = CoveredBy(rows);
        var uids = new List<EntityUid>();
        foreach (var row in rows)
        {
            if (_ticked.Contains(row.Uid) && !covered.Contains(row.Uid))
                uids.Add(row.Uid);
        }

        return uids;
    }

    /// <summary>
    ///     Remembers what the Sell selected button was armed for.
    /// </summary>
    public void SnapshotArmedSale(IReadOnlyList<KsTguiSellHatchRowModel> rows)
    {
        _armedSale = SaleUids(rows);
    }

    /// <summary>
    ///     Whether the selection still sells what the button was armed for.
    /// </summary>
    public bool MatchesArmedSale(IReadOnlyList<KsTguiSellHatchRowModel> rows)
    {
        return Enumerable.SequenceEqual(SaleUids(rows), _armedSale);
    }
}
