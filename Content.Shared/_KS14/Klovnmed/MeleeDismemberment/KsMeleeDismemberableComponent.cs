using Content.Shared.Body;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.MeleeDismemberment;

/// <summary>
///     On a body: the parts that a sharp held weapon can hack off through the dismember verb.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsMeleeDismembermentSystem))]
public sealed partial class KsMeleeDismemberableComponent : Component
{
    [DataField(required: true)]
    public Dictionary<ProtoId<OrganCategoryPrototype>, KsMeleeDismemberablePart> Parts = new();

    /// <summary>
    ///     Time taken by each swing of a weapon that attacks once a second. One that attacks twice as fast takes half.
    /// </summary>
    [DataField]
    public TimeSpan SwingDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     Weapons whose hit deals less weakening damage than this can't be used.
    /// </summary>
    [DataField]
    public float MinimumWeaponDamage = 8f;
}

[DataDefinition]
public sealed partial class KsMeleeDismemberablePart
{
    /// <summary>
    ///     What the part is called; takes <c>case</c>, "nominative" or "accusative".
    /// </summary>
    [DataField(required: true)]
    public LocId Name;

    /// <summary>
    ///     How much damage the part takes to come off, on a body that isn't weakened.
    /// </summary>
    [DataField(required: true)]
    public float Threshold;

    /// <summary>
    ///     Whether this can only be done to someone who can't act.
    /// </summary>
    [DataField]
    public bool RequiresIncapacitated;
}
