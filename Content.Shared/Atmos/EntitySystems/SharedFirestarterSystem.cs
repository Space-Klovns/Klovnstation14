using Content.Shared.Actions;
using Content.Shared.Atmos.Components;

namespace Content.Shared.Atmos.EntitySystems;

public abstract partial class SharedFirestarterSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actionsSystem = default!;

    // KS14 start: upstream #47254, initialize actions on MapInit
    /// <summary>
    /// Adds the firestarter action.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<FirestarterComponent> ent, ref MapInitEvent args)
    {
        var component = ent.Comp;
        _actionsSystem.AddAction(ent, ref component.FireStarterActionEntity, component.FireStarterAction, ent);
        Dirty(ent);
    }
    // KS14 end
}
