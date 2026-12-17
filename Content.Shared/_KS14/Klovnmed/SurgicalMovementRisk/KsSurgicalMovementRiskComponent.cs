using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.SurgicalMovementRisk;

/// <summary>
///     Walking about mid-surgery, on one of <see cref="Risks"/>' construction nodes, may make the wound bleed, or knock
///         the patient out (<see cref="KsSurgicalMovementRiskSystem"/>).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSurgicalMovementRiskSystem))]
public sealed partial class KsSurgicalMovementRiskComponent : Component
{
    /// <summary>
    ///     What can go wrong on each construction node, as an open incision or ribcage.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<string, KsSurgicalMovementRisk> Risks = new();

    /// <summary>
    ///     How often walking is checked.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How fast counts as walking.
    /// </summary>
    [DataField]
    public float MinSpeed = 0.5f;

    /// <summary>
    ///     The node it is on, if it is one of <see cref="Risks"/>. Only the server knows the node, so it mirrors it here.
    /// </summary>
    [AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public string? Node;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextCheck;
}

[DataDefinition]
public sealed partial class KsSurgicalMovementRisk
{
    /// <summary>
    ///     The chance, each check spent walking, that something goes wrong.
    /// </summary>
    [DataField(required: true)]
    public float Chance;

    /// <summary>
    ///     How much more it bleeds when something goes wrong.
    /// </summary>
    [DataField]
    public float Bleed;

    /// <summary>
    ///     How long it is knocked out for when something goes wrong, if at all.
    /// </summary>
    [DataField]
    public TimeSpan? Unconscious;

    /// <summary>
    ///     Told the patient when something goes wrong.
    /// </summary>
    [DataField]
    public LocId? Popup;
}
