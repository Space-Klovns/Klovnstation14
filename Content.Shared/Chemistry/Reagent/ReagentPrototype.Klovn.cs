namespace Content.Shared.Chemistry.Reagent;

public sealed partial class ReagentPrototype
{
    /// <summary>
    ///     If true, bleeding never takes this reagent out of the blood; the rest of what bleeds out still goes.
    /// </summary>
    [DataField]
    public bool KsStaysInBlood;
}
