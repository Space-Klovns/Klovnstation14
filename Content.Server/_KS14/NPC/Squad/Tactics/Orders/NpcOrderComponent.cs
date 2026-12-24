namespace Content.Server._KS14.NPC.Squad.Tactics.Orders;

/// <summary>
///     The order a squad's tactics have given this NPC, if any. See <see cref="NpcSquadOrderSystem"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(NpcSquadOrderSystem))]
public sealed partial class NpcOrderComponent : Component
{
    [ViewVariables]
    public NpcOrder? Order;
}
