using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Actions;

/// <summary>
/// An action that comes and goes with circumstances. The action bar never remembers where it was, so it cannot push the
/// player's other hotkeys along by returning to an old slot. Give it a high action priority to keep it last.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsActionBarUnsavedComponent : Component;
