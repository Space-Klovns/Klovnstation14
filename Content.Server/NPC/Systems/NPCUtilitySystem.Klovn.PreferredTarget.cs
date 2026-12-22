namespace Content.Server.NPC.Systems;

public sealed partial class NPCUtilitySystem
{
    /// <summary>
    /// The blackboard key that, set to an entity, has every query favour that candidate over the others.
    /// The considerations still veto it as they would any other.
    /// </summary>
    public const string KsPreferredTargetKey = "KsPreferredTarget";

    private const float KsUnpreferredWeight = 0.05f;
}
