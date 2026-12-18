using Content.Client.UserInterface.Controls;
using Content.Shared.Localizations;
using Content.Shared._KS14.Storage.RadialPick;
using Content.Shared.Storage;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Storage.RadialPick;

/// <summary>
///     A radial menu of what the storage holds; picking one takes it into hand.
/// </summary>
[UsedImplicitly]
public sealed partial class KsStorageRadialPickBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private ContentLocalizationManager _contentLocalizationManager = default!;

    private SimpleRadialMenu? _menu;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<SimpleRadialMenu>();
        _menu.SetButtons(GetButtons());
        _menu.OpenOverMouseScreenPosition();
    }

    private List<RadialMenuOptionBase> GetButtons()
    {
        var buttons = new List<RadialMenuOptionBase>();
        if (!EntMan.TryGetComponent<StorageComponent>(Owner, out var storageComponent))
            return buttons;

        foreach (var itemUid in storageComponent.Container.ContainedEntities)
        {
            buttons.Add(new RadialMenuActionOption<NetEntity>(Pick, EntMan.GetNetEntity(itemUid))
            {
                IconSpecifier = RadialMenuIconSpecifier.With(itemUid),
                ToolTip = _contentLocalizationManager.GetLocalizedEntityName(itemUid, EntMan, EntMan.GetComponent<MetaDataComponent>(itemUid).EntityName),
            });
        }

        return buttons;
    }

    private void Pick(NetEntity item)
    {
        SendPredictedMessage(new KsStorageRadialPickMessage(item));
    }
}
