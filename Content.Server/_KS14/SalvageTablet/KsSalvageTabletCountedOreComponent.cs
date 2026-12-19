namespace Content.Server._KS14.SalvageTablet;

/// <summary>
///     On a stack of ore: how many of its units are spent, having gone into an ore bag while a logged-in S.P.A.M. counted
///         for it. A unit counts toward a task only that first time, so the number follows the units when stacks merge or
///         split. Saved with the map, so a reload doesn't make spent ore fresh again.
/// </summary>
[RegisterComponent]
[Access(typeof(KsSalvageTabletOreSystem))]
public sealed partial class KsSalvageTabletCountedOreComponent : Component
{
    /// <remarks>
    ///     Saved as <c>counted</c>, from before the units were called spent.
    /// </remarks>
    [DataField("counted")]
    public int Spent;
}
