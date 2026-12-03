using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.WallHealer;

/// <summary>
///     What an ID card's holder has spent of each wall healer allowance. Added to an ID card the first time a healer
///         charges it. What has been spent recovers steadily, so what is left is worked out when it is read rather
///         than ticked up.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsWallHealerSystem))]
public sealed partial class KsWallHealerAllowanceComponent : Component
{
    /// <summary>
    ///     What has been spent of each allowance. One never spent from, or fully recovered since, may be left out.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Dictionary<ProtoId<KsWallHealerAllowancePrototype>, KsWallHealerAllowanceSpending> Spending = new();
}

/// <summary>
///     How much of an allowance had been spent at <see cref="SpentAt"/>.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public partial record struct KsWallHealerAllowanceSpending
{
    [DataField]
    public float Spent;

    [DataField]
    public TimeSpan SpentAt;

    public KsWallHealerAllowanceSpending(float spent, TimeSpan spentAt)
    {
        Spent = spent;
        SpentAt = spentAt;
    }
}
