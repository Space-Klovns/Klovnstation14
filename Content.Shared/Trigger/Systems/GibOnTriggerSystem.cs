using Content.Shared.Gibbing;
using Content.Shared.Inventory;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Whitelist; // KS14

namespace Content.Shared.Trigger.Systems;

public sealed partial class GibOnTriggerSystem : XOnTriggerSystem<GibOnTriggerComponent>
{
    [Dependency] private GibbingSystem _gibbing = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!; // KS14

    protected override void OnTrigger(Entity<GibOnTriggerComponent> ent, EntityUid target, ref TriggerEvent args)
    {
        if (ent.Comp.DeleteItems)
        {
            var items = _inventory.GetHandOrInventoryEntities(target);
            foreach (var item in items)
            {
                if (_whitelistSystem.IsWhitelistPass(ent.Comp.SpareItems, item) /* KS14: spared items stay */)
                    continue;

                PredictedQueueDel(item);
            }
        }

        _gibbing.Gib(target, user: args.User, doGibVisFx: ent.Comp.DoGibVisFx /* KS14 */);
        args.Handled = true;
    }
}
