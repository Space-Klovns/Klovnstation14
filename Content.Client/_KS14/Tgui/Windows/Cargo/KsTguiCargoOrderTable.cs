using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Windows.Cargo;

/// <summary>
///     The table of orders the request and checkout pages share: id, object, orderer, account and cost, with one column of the
///         page's own after the orderer and another at the end.
/// </summary>
public sealed class KsTguiCargoOrderTable : KsTguiTable
{
    private readonly IPrototypeManager _prototypeManager;
    private readonly SpriteSystem _spriteSystem;

    /// <param name="detailColumn">The heading of the page's own column in the middle.</param>
    /// <param name="lastColumn">The heading of the page's own column at the end.</param>
    public KsTguiCargoOrderTable(IPrototypeManager prototypeManager, SpriteSystem spriteSystem, LocId detailColumn, LocId lastColumn)
    {
        _prototypeManager = prototypeManager;
        _spriteSystem = spriteSystem;
        HorizontalExpand = true;

        var headerRow = new KsTguiTableRow { Header = true };
        AddChild(headerRow);
        AddHeader(headerRow, "ks-tgui-cargo-column-id");
        AddHeader(headerRow, "ks-tgui-cargo-column-object", expand: true);
        AddHeader(headerRow, "ks-tgui-cargo-column-orderer");
        AddHeader(headerRow, detailColumn, expand: true);
        AddHeader(headerRow, "ks-tgui-cargo-column-account");
        AddHeader(headerRow, "ks-tgui-cargo-column-cost");
        AddHeader(headerRow, lastColumn);
    }

    /// <param name="detail">What goes in the page's own column in the middle.</param>
    /// <param name="last">What goes in the page's own column at the end.</param>
    public void AddOrder(
        int orderId,
        ProtoId<CargoProductPrototype> productId,
        int quantity,
        string? requester,
        ProtoId<CargoAccountPrototype> accountId,
        Control detail,
        Control last)
    {
        var product = _prototypeManager.Index(productId);
        var account = _prototypeManager.Index(accountId);

        // tgui stripes the rows of the cart and the request list, the header row counting as the first.
        var orderRow = new KsTguiTableRow { Candystripe = true };
        AddChild(orderRow);

        orderRow.AddChild(new Label { Text = $"#{orderId}", FontColorOverride = KsTguiPalettes.Label });
        orderRow.AddChild(MakeObjectCell(product, quantity));
        orderRow.AddChild(new Label
        {
            Text = !string.IsNullOrEmpty(requester)
                ? requester
                : Loc.GetString("cargo-console-menu-order-row-alerts-requester-unknown"),
            FontColorOverride = Color.White,
        });
        orderRow.AddChild(detail);
        orderRow.AddChild(new Label { Text = Loc.GetString(account.Code), FontColorOverride = account.Color });
        orderRow.AddChild(new Label
        {
            Text = Loc.GetString("cargo-console-menu-points-amount", ("amount", product.Cost * quantity)),
            FontColorOverride = KsTguiCargoColors.Gold,
        });
        orderRow.AddChild(last);
    }

    private BoxContainer MakeObjectCell(CargoProductPrototype product, int quantity)
    {
        var cell = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = 4,
        };
        cell.AddChild(new TextureRect
        {
            Texture = _spriteSystem.Frame0(_prototypeManager.Index<EntityPrototype>(product.Product)),
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            MinSize = new Vector2(24f, 24f),
            MaxSize = new Vector2(24f, 24f),
        });
        cell.AddChild(new Label
        {
            Text = $"{product.Name} x{quantity}",
            VerticalAlignment = VAlignment.Center,
        });
        return cell;
    }

    private static void AddHeader(KsTguiTableRow headerRow, LocId key, bool expand = false)
    {
        headerRow.AddChild(new Label
        {
            Text = Loc.GetString(key),
            FontColorOverride = Color.Gray,
            HorizontalExpand = expand,
        });
    }
}
