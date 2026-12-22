using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Marks a body that has used up the one time that it can be reanimated. Only added at runtime.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodSpentComponent : Component
{
    // Only sent to those who may know it: KsSharedFloodFormSystem.CanSeeHiveInfo.
    public override bool SessionSpecific => true;
}
