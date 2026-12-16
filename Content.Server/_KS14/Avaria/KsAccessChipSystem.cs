using Content.Server.Lathe;
using Content.Shared._KS14.Avaria;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Lathe;
using Content.Shared.Materials;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Avaria;

[RegisterComponent]
public sealed partial class KsAccessChipReaderComponent : Component
{
    [DataField] public List<string> Slots = new();
}

public sealed partial class KsAccessChipSystem : EntitySystem
{
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private LatheSystem _lathe = default!;
    [Dependency] private SharedMaterialStorageSystem _materials = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAccessChipReaderComponent, LatheGetRecipesEvent>(OnRecipes);
        SubscribeLocalEvent<KsAccessChipReaderComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<KsAccessChipReaderComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnRecipes(EntityUid uid, KsAccessChipReaderComponent reader, LatheGetRecipesEvent args)
    {
        foreach (var slot in reader.Slots)
        {
            if (!TryComp<KsAccessChipComponent>(_slots.GetItemOrNull(uid, slot), out var chip))
                continue;
            args.Recipes.UnionWith(chip.Recipes);
            _lathe.AddRecipesFromPacks(args.Recipes, chip.Packs);
        }
    }

    private void OnInserted(EntityUid uid, KsAccessChipReaderComponent reader, EntInsertedIntoContainerMessage args)
    {
        if (reader.Slots.Contains(args.Container.ID)) Refresh(uid);
    }

    private void OnRemoved(EntityUid uid, KsAccessChipReaderComponent reader, EntRemovedFromContainerMessage args)
    {
        if (reader.Slots.Contains(args.Container.ID)) Refresh(uid);
    }

    private void Refresh(EntityUid uid)
    {
        _materials.UpdateMaterialWhitelist(uid);
        _lathe.UpdateUserInterfaceState(uid);
    }
}
