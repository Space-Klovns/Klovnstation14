using Content.Shared._KS14.Klovnmed.ItemLimb;
using Content.Shared.Hands;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Klovnmed.ItemLimb;

/// <summary>
///     Draws an item limb on its body's layer for its slot: as its rule draws it in that category, else as the slot's
///         sprite, else, in a slot with a hand, as the item held in it, the way a held item is drawn.
/// </summary>
public sealed partial class KsItemLimbSystem : KsSharedItemLimbSystem
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    protected override void UpdateVisuals(Entity<KsItemLimbComponent> entity, EntityUid bodyUid, bool attached)
    {
        if (!TryGetSlot(bodyUid, entity.Comp.Category, out var slot) ||
            !_spriteSystem.LayerMapTryGet(bodyUid, slot.Layer, out var index, false))
        {
            return;
        }

        if (!attached || GetLayerData(entity, bodyUid, slot) is not { } layerData)
        {
            _spriteSystem.LayerSetRsiState(bodyUid, index, RSI.StateId.Invalid);
            return;
        }

        _spriteSystem.LayerSetData(bodyUid, index, layerData);
    }

    private PrototypeLayerData? GetLayerData(Entity<KsItemLimbComponent> entity, EntityUid bodyUid, KsItemLimbSlot slot)
    {
        if (_prototypeManager.TryIndex(entity.Comp.Rule, out var rule) &&
            rule.Layers.TryGetValue(entity.Comp.Category, out var ruleLayer))
        {
            return ruleLayer;
        }

        if (slot.Sprite is { } slotLayer)
            return slotLayer;

        if (slot.Hand == null)
            return null;

        var ev = new GetInhandVisualsEvent(bodyUid, slot.Location);
        RaiseLocalEvent(entity, ev);
        return ev.Layers.Count > 0 ? ev.Layers[0].Item2 : null;
    }
}
