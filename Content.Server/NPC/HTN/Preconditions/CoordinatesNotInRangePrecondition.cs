using Robust.Shared.Map;

namespace Content.Server.NPC.HTN.Preconditions;

/// <summary>
/// Is the specified coordinate not in range of us.
/// </summary>
public sealed partial class CoordinatesNotInRangePrecondition : HTNPrecondition
{
    [Dependency] private IEntityManager _entManager = default!;
    private SharedTransformSystem _transformSystem = default!;
    private Content.Shared._KS14.Planet.KsPlanetWrapSystem _ksPlanetWrap = default!; // KS14

    [DataField("targetKey", required: true)] public string TargetKey = default!;

    [DataField("rangeKey", required: true)]
    public string RangeKey = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _transformSystem = sysManager.GetEntitySystem<SharedTransformSystem>();
        _ksPlanetWrap = sysManager.GetEntitySystem<Content.Shared._KS14.Planet.KsPlanetWrapSystem>(); // KS14
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        if (!blackboard.TryGetValue<EntityCoordinates>(NPCBlackboard.OwnerCoordinates, out var coordinates, _entManager))
            return false;

        if (!blackboard.TryGetValue<EntityCoordinates>(TargetKey, out var target, _entManager))
            return false;

        return !_ksPlanetWrap.InRange(coordinates, target, blackboard.GetValueOrDefault<float>(RangeKey, _entManager)); // KS14: _transformSystem.InRange
    }
}
