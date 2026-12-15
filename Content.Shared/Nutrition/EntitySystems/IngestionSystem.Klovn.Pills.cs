namespace Content.Shared.Nutrition.EntitySystems;

public sealed partial class IngestionSystem
{
    /// <summary>
    /// The stomach solution an edible goes into when swallowed, null for the stomach's main one.
    /// </summary>
    private string? KsGetStomachSolution(EntityUid food)
    {
        return GetEdibleType(food) is { } edibleType ? ProtoMan.Index(edibleType).KsStomachSolution : null;
    }
}
