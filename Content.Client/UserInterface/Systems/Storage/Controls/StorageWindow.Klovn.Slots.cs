using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Storage;
using Content.Shared.Containers.ItemSlots;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace Content.Client.UserInterface.Systems.Storage.Controls;

// The row above the grid showing a storage's slotted items (KsStorageSlotsComponent), drawn as their sprites at the
// grid's scale with no cells behind them. Clicking one acts as clicking a stored item; clicking the row with something
// in hand puts it in a free slot.
public sealed partial class StorageWindow
{
    /// <summary>
    ///     The grid draws its tile textures at this scale, so slotted items match the stored ones.
    /// </summary>
    private static readonly Vector2 KsSlotSpriteScale = new(2, 2);

    private readonly LayoutContainer _ksSlotRow = new() { Visible = false, MouseFilter = MouseFilterMode.Stop };
    private readonly List<EntityUid?> _ksShownSlotItems = new();
    private readonly List<EntityUid?> _ksSlotItemsScratch = new();

    /// <summary>
    ///     Set when the window shows another storage, so the row rebuilds even if both show nothing.
    /// </summary>
    private bool _ksSlotRowStale = true;

    private void KsInitializeSlotRow()
    {
        _ksSlotRow.OnKeyBindDown += args =>
        {
            if (args.Function != EngineKeyFunctions.UIClick || StorageEntity == null)
                return;

            _entity.RaisePredictiveEvent(new KsStorageInsertIntoSlotEvent(_entity.GetNetEntity(StorageEntity.Value)));
            args.Handle();
        };
    }

    /// <summary>
    ///     Rebuilds the row when what sits in the shown slots changed. Cheap enough for every frame: a few slot lookups.
    /// </summary>
    private void KsUpdateSlotRow()
    {
        _ksSlotItemsScratch.Clear();
        if (StorageEntity is { } storage && _entity.TryGetComponent<KsStorageSlotsComponent>(storage, out var slots))
        {
            var itemSlotsSystem = _entity.System<ItemSlotsSystem>();
            foreach (var entry in slots.Slots)
            {
                _ksSlotItemsScratch.Add(itemSlotsSystem.GetItemOrNull(storage, entry.Slot));
            }
        }

        if (!_ksSlotRowStale && _ksSlotItemsScratch.SequenceEqual(_ksShownSlotItems))
            return;

        _ksSlotRowStale = false;

        _ksShownSlotItems.Clear();
        _ksShownSlotItems.AddRange(_ksSlotItemsScratch);
        KsBuildSlotRow();
    }

    private void KsBuildSlotRow()
    {
        _ksSlotRow.RemoveAllChildren();
        _ksSlotRow.Visible = false;

        if (StorageEntity is not { } storage
            || !_entity.TryGetComponent<KsStorageSlotsComponent>(storage, out var slots)
            || _emptyTexture == null)
            return;

        var cellWidth = _emptyTexture.Size.X * KsSlotSpriteScale.X;
        var rowHeight = 0f;
        for (var i = 0; i < slots.Slots.Count && i < _ksShownSlotItems.Count; i++)
        {
            if (_ksShownSlotItems[i] is not { } item)
                continue;

            var view = new SpriteView
            {
                Scale = KsSlotSpriteScale,
                OverrideDirection = Direction.South,
                MouseFilter = MouseFilterMode.Stop,
            };
            view.SetEntity(item);
            view.OnKeyBindDown += args =>
            {
                if (args.Function != EngineKeyFunctions.UIClick)
                    return;

                _entity.RaisePredictiveEvent(new KsStorageInteractWithSlotItemEvent(_entity.GetNetEntity(storage), _entity.GetNetEntity(item)));
                args.Handle();
            };

            // As tall as the sprite actually draws, so the row stays compact.
            view.Measure(new Vector2(float.PositiveInfinity, float.PositiveInfinity));
            rowHeight = MathF.Max(rowHeight, view.DesiredSize.Y);

            _ksSlotRow.AddChild(view);
            LayoutContainer.SetPosition(view, new Vector2(slots.Slots[i].Column * cellWidth, 0f));
        }

        _ksSlotRow.MinHeight = rowHeight;
        _ksSlotRow.Visible = rowHeight > 0f;
    }
}
