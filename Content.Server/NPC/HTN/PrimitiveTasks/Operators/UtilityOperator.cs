using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Utilises a <see cref="UtilityQueryPrototype"/> to determine the best target and sets it to the Key.
/// </summary>
public sealed partial class UtilityOperator : HTNOperator
{
    [Dependency] private IEntityManager _entManager = default!;

    [DataField] public string Key = "Target";

    [DataField] public ReturnTypeResult ReturnType = ReturnTypeResult.Highest;

    /// <summary>
    /// The EntityCoordinates of the specified target.
    /// </summary>
    [DataField]
    public string KeyCoordinates = "TargetCoordinates";

    [DataField("proto", required: true)]
    public ProtoId<UtilityQueryPrototype> Prototype;

    // KS14: ANK: start
    /// <summary>
    ///     If true, the plan is invalidated if there is no highest result (given <see cref="ReturnType"/> is <see cref="ReturnTypeResult.Highest"/>).
    ///         Otherwise, the plan will succeed however no target will be added to the blackboard.
    /// </summary>
    [DataField] public bool InvalidatePlanOnNoHighest = true;
    // KS14: ANK: end

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var utilitySystem = _entManager.System<NPCUtilitySystem>(); // KS14: each case queries for what it needs
        Dictionary<string, object> effects;

        switch (ReturnType)
        {
            case ReturnTypeResult.Highest:
                var target = utilitySystem.KsGetHighest(blackboard, Prototype); // KS14: without building every result

                if (!target.IsValid())
                {
                    return (!InvalidatePlanOnNoHighest /* KS14: ANK: InvalidatePlanOnNoHighest */, new Dictionary<string, object>());
                }

                effects = new Dictionary<string, object>()
                {
                    {Key, target},
                    {KeyCoordinates, new EntityCoordinates(target, Vector2.Zero)},
                };

                // KS14 start: what the owner believes about the target, see UtilityOperator.Klovn.Perception
                if (!TryAddPerceptionEffects(blackboard, target, effects))
                    return (false, null);
                // KS14 end

                return (true, effects);

            case ReturnTypeResult.EnumerableDescending:
                var targetList = utilitySystem.GetEntities(blackboard, Prototype).GetEnumerable(); // KS14

                effects = new Dictionary<string, object>()
                {
                    {"TargetList", targetList},
                };

                return (true, effects);

            default:
                throw new NotImplementedException();
        }
    }

    public enum ReturnTypeResult
    {
        Highest,
        EnumerableDescending
    }
}
