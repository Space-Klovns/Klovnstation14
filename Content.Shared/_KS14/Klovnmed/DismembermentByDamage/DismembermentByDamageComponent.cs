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
    ///         <see cref="AccumulatedWeakening">weakened</see>.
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
    ///     How any threshold of this body falls with its damage, other than <see cref="AccumulatedDamageThreshold"/>.
    /// </summary>
    /// <seealso cref="DismembermentByDamageSystem.GetThresholdMultiplier"/>
    [DataField]
    public KsDismembermentWeakening Weakening = new();

    /// <summary>
    ///     How <see cref="AccumulatedDamageThreshold"/> falls with the body's damage. Apart from the others, as losing a
    ///         limb to ordinary hits should take far more than losing one that is being hacked at.
    /// </summary>
    [DataField]
    public KsDismembermentWeakening AccumulatedWeakening = new();

    public float LastAccumulatedDamage = 0f;

    [AutoNetworkedField, AutoPausedField]
    public TimeSpan LastUpdate = TimeSpan.MinValue;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NextFuckup = TimeSpan.MinValue;
}
