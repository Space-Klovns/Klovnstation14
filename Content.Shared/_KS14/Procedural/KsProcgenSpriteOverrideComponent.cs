using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Procedural;

/// <summary>Static client Sprite input attached by room copying. Null is unset and empty removes Sprite.</summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
public sealed partial class KsProcgenSpriteOverrideComponent : Component
{
    public const int MaximumImageBytes = 8192;

    [AutoNetworkedField]
    public string? Image;
}
