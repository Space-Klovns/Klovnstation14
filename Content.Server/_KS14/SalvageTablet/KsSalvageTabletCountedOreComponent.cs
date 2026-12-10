namespace Content.Server._KS14.SalvageTablet;

/// <summary>
///     On a stack of ore: how many of its units have been in an ore bag already. A unit counts toward a S.P.A.M. task
///         only the first time it is bagged, so the number follows the units when stacks merge or split.
/// </summary>
[RegisterComponent]
[Access(typeof(KsSalvageTabletOreSystem))]
public sealed partial class KsSalvageTabletCountedOreComponent : Component
{
    [DataField]
    public int Counted;
}
