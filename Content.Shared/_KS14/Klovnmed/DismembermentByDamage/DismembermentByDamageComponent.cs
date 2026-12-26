using Content.Shared.Body;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Klovnmed.DismembermentByDamage;

[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(DismembermentByDamageSystem))]
public sealed partial class DismembermentByDamageComponent : Component
{
    /// <summary>
    ///     Damage of these types, summed, accumulates towards losing a part.
    /// </summary>
    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadWrite)]
    public HashSet<ProtoId<DamageTypePrototype>> DamageTypes = new();

    /// <summary>
    ///     A single hit must deal more than this to accumulate at all.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public float DeltaDamageThreshold = 20f;

    /// <summary>
    ///     Accumulated damage threshold for something to ever happen, on a body that isn't
    ///         <see cref="WeakeningStart">weakened</see>.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public float AccumulatedDamageThreshold = 220f;

    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadWrite)]
    public HashSet<ProtoId<OrganCategoryPrototype>> OrganCategories;

    /// <summary>
    ///     Types of the damage on the body that weaken it, making its parts easier to take off.
    /// </summary>
    /// <seealso cref="DismembermentByDamageSystem.GetThresholdMultiplier"/>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public HashSet<ProtoId<DamageTypePrototype>> WeakeningDamageTypes = new() { "Blunt", "Slash", "Piercing", "Heat" };

    /// <summary>
    ///     How much weakening damage the body takes before dismemberment thresholds start to fall.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public float WeakeningStart = 200f;

    /// <summary>
    ///     The weakening damage at which thresholds reach <see cref="MinimumThresholdMultiplier"/>, and fall no further.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public float WeakeningEnd = 400f;

    /// <summary>
    ///     What a fully weakened body's dismemberment thresholds are multiplied by.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public float MinimumThresholdMultiplier = 0.25f;

    public float LastAccumulatedDamage = 0f;

    [AutoNetworkedField, AutoPausedField]
    public TimeSpan LastUpdate = TimeSpan.MinValue;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextFuckup = TimeSpan.MinValue;
}
