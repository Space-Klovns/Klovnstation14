using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.OrganDamage;

/// <summary>
///     Damage done to a single organ, apart from its body's. Added to an organ when it is first damaged.
///         It recovers over time, evaluated only when asked for.
/// </summary>
/// <remarks>
///     Only hacking a part off uses this so far. Making anything else deal or read it is a balance decision.
/// </remarks>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsOrganDamageSystem))]
public sealed partial class KsOrganDamageComponent : Component
{
    /// <summary>
    ///     The damage as of <see cref="LastUpdate"/>, not now.
    /// </summary>
    /// <seealso cref="KsOrganDamageSystem.GetDamage"/>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float LastDamage;

    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan LastUpdate;

    /// <summary>
    ///     How much damage goes away every second.
    /// </summary>
    [DataField]
    public float RecoveryPerSecond = 0.5f;
}
