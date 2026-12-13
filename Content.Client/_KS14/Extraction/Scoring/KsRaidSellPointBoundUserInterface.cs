using Content.Client._KS14.Tgui.Windows.Fence;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Localizations;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     The client's end of the hatch's sell window. The hatch's rate, the loot stamps, the player's things and their
///         scrip are component state the client already has, so there is no BUI state: <see cref="KsRaidSellPointSystem"/>
///         calls <see cref="Refresh"/> when any of them changes, and the window rebuilds once in its next frame.
/// </summary>
public sealed partial class KsRaidSellPointBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private ContentLocalizationManager _contentLocalizationManager = default!;

    private KsTguiSellHatchWindow? _window;
    private KsRaidSellHatchModelBuilder? _modelBuilder;

    public KsTguiSellHatchWindow? Window => _window;

    protected override void Open()
    {
        base.Open();

        _modelBuilder = new KsRaidSellHatchModelBuilder(EntMan, _contentLocalizationManager);
        _window = this.CreateWindow<KsTguiSellHatchWindow>();
        if (EntMan.TryGetComponent(Owner, out MetaDataComponent? metaDataComponent))
            _window.Title = _contentLocalizationManager.GetLocalizedEntityName(Owner, EntMan, metaDataComponent.EntityName);

        _window.OnSell += Sell;
        _window.OnRebuildRequested += Update;
        _window.OnSelectionChanged += ShowQuotedTotals;
        Update();
    }

    /// <summary>
    ///     Something the window shows may have changed: it rebuilds in its next frame, once however often this is called.
    /// </summary>
    public void Refresh()
    {
        _window?.MarkDirty();
    }

    public override void Update()
    {
        base.Update();

        if (_window == null || _modelBuilder == null)
            return;

        EntMan.TryGetComponent(Owner, out KsRaidSellPointComponent? sellPointComponent);
        _window.Update(_modelBuilder.Build(Owner, PlayerManager.LocalEntity, sellPointComponent));
    }

    /// <summary>
    ///     The window's totals as the hatch would pay them, bonus included, so a wanted item counts once however many are
    ///         picked.
    /// </summary>
    private void ShowQuotedTotals()
    {
        if (_window == null || _modelBuilder == null || PlayerManager.LocalEntity is not { } user)
            return;

        EntMan.TryGetComponent(Owner, out KsRaidSellPointComponent? sellPointComponent);
        if (_modelBuilder.QuoteScrip(Owner, user, sellPointComponent, _window.SelectedSaleUids) is { } selectedScrip)
            _window.SetSelectedTotal(selectedScrip);

        if (_modelBuilder.QuoteScrip(Owner, user, sellPointComponent, _window.EverythingSaleUids) is { } everythingScrip)
            _window.SetEverythingTotal(everythingScrip);
    }

    /// <summary>
    ///     Asks the hatch to buy these items. Predicted: the shared handler runs here too, so the sale shows at
    ///         once. The server checks every item again.
    /// </summary>
    public void Sell(IReadOnlyList<EntityUid> items)
    {
        var netEntities = new List<NetEntity>(items.Count);
        foreach (var itemUid in items)
        {
            netEntities.Add(EntMan.GetNetEntity(itemUid));
        }

        SendPredictedMessage(new KsRaidSellPointSellMessage(netEntities));
        Refresh();
    }
}
