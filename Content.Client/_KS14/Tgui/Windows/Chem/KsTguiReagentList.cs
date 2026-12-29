using Content.Client._KS14.Tgui.Controls;
using Content.Client.Stylesheets;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Windows.Chem;

/// <summary>
///     What the ChemMaster's buffer or one of its containers holds: the total, then a row per reagent, with the transfer
///         amounts where it can be moved.
/// </summary>
public sealed class KsTguiReagentList : BoxContainer
{
    private readonly KsTguiAnimatedNumber _total = MakeVolume();

    // The rows are rebuilt on every state, and their amounts outlive them.
    private readonly KsTguiAnimatedNumberPool<(string Name, ReagentId Reagent)> _rowNumbers = new(MakeRowVolume);

    private bool _shownOnce;

    /// <summary>
    ///     The player wants this much of a reagent moved.
    /// </summary>
    public event Action<ReagentId, ChemMasterReagentAmount>? OnAmountPressed;

    public KsTguiReagentList()
    {
        Orientation = LayoutOrientation.Vertical;
        HorizontalExpand = true;
    }

    /// <summary>
    ///     Where a volume seen for the first time starts. tgui starts them all from 0 (<c>initial={0}</c>), which counts every
    ///         one up each time the window opens, so that is kept for what arrives while it is open.
    /// </summary>
    private float? NewVolumeStart => _shownOnce ? 0f : null;

    /// <summary>
    ///     Lists nothing and says why.
    /// </summary>
    public void ShowEmpty(string reason)
    {
        RemoveAllChildren();
        AddChild(new Label { Text = reason });
        _total.ShowText(string.Empty); // the next amount starts over, not from the one that left
        _rowNumbers.Sweep();
        _shownOnce = true;
    }

    /// <param name="heading">What comes before the total.</param>
    /// <param name="unit">What comes after it.</param>
    /// <param name="canMove">Whether the rows offer amounts to transfer.</param>
    public void Show(string heading, FixedPoint2 total, string unit, IEnumerable<KsReagentListRow> rows, bool canMove)
    {
        RemoveAllChildren();

        _total.Initial = NewVolumeStart;
        _total.Format = displayed => $"{Units(displayed)}{unit}";
        _total.Value = (float)total;
        _total.Orphan(); // still inside the last state's header

        var header = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
        header.AddChild(new Label { Text = heading });
        header.AddChild(_total);
        AddChild(header);

        foreach (var row in rows)
            AddChild(MakeRow(row, canMove));

        _rowNumbers.Sweep();
        _shownOnce = true;
    }

    /// <summary>
    ///     One reagent: name and amount at the left, its colour, then the transfer amounts when it can be moved.
    /// </summary>
    private BoxContainer MakeRow(KsReagentListRow reagent, bool canMove)
    {
        var row = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 1 };
        row.AddChild(new Label { Text = $"{reagent.Name}: " });
        var quantityNumber = _rowNumbers.Get((reagent.Name, reagent.Reagent));
        quantityNumber.Initial = NewVolumeStart;
        quantityNumber.Value = (float)reagent.Quantity;
        row.AddChild(quantityNumber);
        row.AddChild(new Control { HorizontalExpand = true });

        if (!canMove)
            return row;

        if (reagent.Color is { } color)
        {
            row.AddChild(new PanelContainer
            {
                VerticalExpand = true,
                MinWidth = 4f,
                Margin = new Thickness(0f, 1f, 4f, 1f),
                PanelOverride = new StyleBoxFlat { BackgroundColor = color },
            });
        }

        foreach (var amount in Enum.GetValues<ChemMasterReagentAmount>())
        {
            var text = amount == ChemMasterReagentAmount.All
                ? Loc.GetString("chem-master-window-buffer-all-amount")
                : ((int)amount).ToString();
            var button = new KsTguiButton { Text = text, Compact = true };
            button.OnPressed += _ => OnAmountPressed?.Invoke(reagent.Reagent, amount);
            row.AddChild(button);
        }

        return row;
    }

    /// <summary>
    ///     A volume that eases to its new value, as tgui's <c>AnimatedNumber</c> in the container headers.
    /// </summary>
    private static KsTguiAnimatedNumber MakeVolume()
    {
        return new KsTguiAnimatedNumber { StyleClasses = { StyleClass.LabelWeak } };
    }

    private static KsTguiAnimatedNumber MakeRowVolume()
    {
        var number = MakeVolume();
        number.Format = displayed => $"{Units(displayed)}u";
        return number;
    }

    private static string Units(float volume)
    {
        return volume.ToString("0.##");
    }
}

/// <param name="Reagent">The reagent, or default for something that is not one, as a pill in a canister.</param>
/// <param name="Color">The bar beside the transfer amounts; null for none.</param>
public readonly record struct KsReagentListRow(ReagentId Reagent, string Name, Color? Color, FixedPoint2 Quantity);
