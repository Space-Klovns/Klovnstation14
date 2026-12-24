using Content.Shared._KS14.MassDriver;
using Content.Shared._KS14.MassDriver.Components;
using Content.Shared._KS14.MassDriver.EntitySystems;

namespace Content.Client._KS14.MassDriver.EntitySystems;

public sealed partial class MassDriverSystem : SharedMassDriverSystem
{
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnDriverState(Entity<MassDriverComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        // Asked of the consoles rather than of the driver, which remembers only the last console linked to it.
        var consoleEnumerator = AllEntityQuery<MassDriverConsoleComponent>();
        while (consoleEnumerator.MoveNext(out var consoleUid, out var consoleComponent))
        {
            if (consoleComponent.MassDrivers.Contains(entity.Owner))
                UpdateUi((consoleUid, consoleComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnConsoleState(Entity<MassDriverConsoleComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        UpdateUi(entity);
    }

    protected override void UpdateUi(Entity<MassDriverConsoleComponent> console)
    {
        if (_userInterfaceSystem.TryGetOpenUi(console.Owner, MassDriverConsoleUiKey.Key, out var boundUserInterface))
            boundUserInterface.Update();
    }

    public override void ChangePowerLoad(EntityUid uid, MassDriverComponent component, float powerLoad) { } // Server side implementation only
}
