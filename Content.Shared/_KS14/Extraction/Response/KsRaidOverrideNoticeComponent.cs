using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Response;

/// <summary>
///     On a raid map: how far the damping override there has got, for every client with an entity on the map, wherever the
///         console is (only those near it have <see cref="KsRaidResonatorControlComponent"/>). No secret: the raid is told
///         of each stage by an announcement. Raid maps are never saved, so this is not a <c>[DataField]</c>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedRaidResonatorControlSystem))]
public sealed partial class KsRaidOverrideNoticeComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public KsRaidResonatorControlStage Stage;
}
