using System.Numerics;
using Content.Client.Clothing;
using Content.Client.Items.Systems;
using Content.Client.Strip;
using Content.Shared._KS14.Accessories;
using Content.Shared.Clothing;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Serialization.Manager;

namespace Content.Client._KS14.Accessories;

/// <summary>
///     Draws the accessories attached to a worn jumpsuit as extra layers over the uniform on the wearer.
/// </summary>
public sealed partial class KsAccessoryVisualsSystem : EntitySystem
{
    [Dependency] private ISerializationManager _serializationManager = default!;
    [Dependency] private KsAccessorySystem _accessorySystem = default!;
    [Dependency] private InventorySystem _inventorySystem = default!;
    [Dependency] private ItemSystem _itemSystem = default!;
    [Dependency] private StrippableSystem _strippableSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<KsAccessoryComponent> _accessoryQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<InventoryComponent> _inventoryQuery = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;

    private const string IconLayerPrefix = "ks-accessory-icon-";
    private const float IconLayerScale = 0.5f;

    // GetEquipmentVisualsEvent is a by-value class event, so the handler can't take an Entity<T> (RA0054).
    [SubscribeLocalEvent(after: [typeof(ClientClothingSystem)])]
    private void OnGetEquipmentVisuals(EntityUid uid, KsAccessoryHolderComponent component, GetEquipmentVisualsEvent args)
    {
        // Only the jumpsuit slot: a jumpsuit held anywhere else draws nothing extra.
        if (!_inventorySystem.TryGetSlot(args.Equipee, args.Slot, out var slotDefinition)
            || (slotDefinition.SlotFlags & SlotFlags.INNERCLOTHING) == 0
            || !_containerSystem.TryGetContainer(uid, component.ContainerId, out var container))
            return;

        var speciesId = _inventoryQuery.CompOrNull(args.Equipee)?.SpeciesId;

        foreach (var accessoryUid in container.ContainedEntities)
        {
            if (!_accessoryQuery.TryComp(accessoryUid, out var accessory)
                || !_spriteQuery.TryComp(accessoryUid, out var accessorySprite)
                || accessorySprite.BaseRSI is not { } rsi)
                continue;

            var layers = new List<PrototypeLayerData>();
            if (_accessorySystem.GetWornVisuals((accessoryUid, accessory), speciesId) is { } speciesLayers)
            {
                layers.AddRange(speciesLayers);
            }
            else
            {
                var state = accessory.WornPrefix == null ? "accessory" : $"{accessory.WornPrefix}-accessory";
                if (speciesId != null && rsi.TryGetState($"{state}-{speciesId}", out _))
                    state = $"{state}-{speciesId}";
                else if (!rsi.TryGetState(state, out _))
                    continue;

                layers.Add(new PrototypeLayerData { State = state });
            }

            var netEntity = GetNetEntity(accessoryUid);
            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];

                // Without a path the wearer's clothing system falls back to the jumpsuit's RSI, not ours. The
                // prototype's own layer data is shared, so it is copied before it is changed.
                if (layer.RsiPath == null && layer.TexturePath == null)
                {
                    layer = _serializationManager.CreateCopy(layer, notNullableOverride: true);
                    layer.RsiPath = rsi.Path.ToString();
                }

                args.Layers.Add(($"ks-accessory-{args.Slot}-{netEntity}-{i}", layer));
            }
        }
    }

    // The container messages are by-value class events, so these handlers can't take an Entity<T> (RA0054).
    [SubscribeLocalEvent]
    private void OnAccessoryInserted(EntityUid uid, KsAccessoryHolderComponent component, EntInsertedIntoContainerMessage args)
    {
        // The worn jumpsuit must be redrawn on its wearer; this fires on prediction and on state application alike.
        RedrawIfAccessoryContainer((uid, component), args.Container);
    }

    [SubscribeLocalEvent]
    private void OnAccessoryRemoved(EntityUid uid, KsAccessoryHolderComponent component, EntRemovedFromContainerMessage args)
    {
        RedrawIfAccessoryContainer((uid, component), args.Container);
    }

    private void RedrawIfAccessoryContainer(Entity<KsAccessoryHolderComponent> holder, BaseContainer container)
    {
        if (container.ID != holder.Comp.ContainerId)
            return;

        _itemSystem.VisualsChanged(holder);
        UpdateIconLayers(holder);

        // An open strip window lists the accessories.
        if (_containerSystem.TryGetContainingContainer((holder, null, null), out var worn))
            _strippableSystem.UpdateUi(worn.Owner);
    }

    /// <summary>
    ///     Shows the attached accessories, small, on the uniform's own sprite: its inventory icon, in hand and on the floor.
    /// </summary>
    public void RefreshIconLayers(Entity<KsAccessoryHolderComponent?> holder)
    {
        if (!Resolve(holder, ref holder.Comp, logMissing: false))
            return;

        UpdateIconLayers((holder.Owner, holder.Comp));
    }

    private void UpdateIconLayers(Entity<KsAccessoryHolderComponent> holder)
    {
        if (!_spriteQuery.TryComp(holder, out var holderSprite))
            return;

        var iconLayers = EnsureComp<KsAccessoryIconLayersComponent>(holder);
        foreach (var key in iconLayers.LayerKeys)
        {
            _spriteSystem.RemoveLayer((holder, holderSprite), key, logMissing: false);
        }

        iconLayers.LayerKeys.Clear();

        if (!_containerSystem.TryGetContainer(holder, holder.Comp.ContainerId, out var container))
            return;

        var drawn = 0;
        foreach (var accessoryUid in container.ContainedEntities)
        {
            if (!_spriteQuery.TryComp(accessoryUid, out var accessorySprite)
                || _spriteSystem.LayerGetEffectiveRsi((accessoryUid, accessorySprite), 0) is not { } rsi
                || _spriteSystem.LayerGetRsiState((accessoryUid, accessorySprite), 0).Name is not { } stateName)
                continue;

            var layerKey = $"{IconLayerPrefix}{GetNetEntity(accessoryUid)}";

            var layer = new PrototypeLayerData
            {
                RsiPath = rsi.Path.ToString(),
                State = stateName,
                Scale = new Vector2(IconLayerScale, IconLayerScale),
                Offset = holder.Comp.IconOffset + holder.Comp.IconOffsetStep * drawn,
                MapKeys = new HashSet<string> { layerKey },
            };
            _spriteSystem.AddLayer((holder, holderSprite), layer, index: null);
            iconLayers.LayerKeys.Add(layerKey);
            drawn++;
        }
    }
}
