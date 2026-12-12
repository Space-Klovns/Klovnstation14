namespace Content.Shared.Nutrition.Prototypes;

public sealed partial class EdiblePrototype
{
    /// <summary>
    /// The stomach solution this goes into when swallowed: <c>ksPillStomach</c>
    /// (<see cref="Content.Shared.Body.Systems.StomachSystem.KsPillSolutionName"/>) or null, for the stomach's main
    /// solution. A stomach without the named solution takes it in its main one.
    /// </summary>
    [DataField]
    public string? KsStomachSolution;
}
