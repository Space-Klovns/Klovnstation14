using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// What a member knows about its hive, kept on its own body so that its player has it before asking.
/// The hive itself stays on the server.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
[Access(typeof(KsSharedFloodHiveStatusSystem))]
public sealed partial class KsFloodHiveStatusComponent : Component
{
    /// <inheritdoc/>
    public override bool SendOnlyToOwner => true;

    /// <summary>
    /// The last report on the hive, or null on a body that no player has had.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public KsFloodHiveReport? Report;

    /// <summary>
    /// When the directive may next be changed.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextDirective;
}
