namespace Content.Shared.Chemistry.Reagent;

public sealed partial class ReagentPrototype
{
    /// <summary>
    ///     How strongly a puddle of this reagent alone reflects what stands over it: the opacity of a reflection where it
    ///         meets the thing it reflects, from 0 to 1. A mixture reflects by the share of each reagent in it.
    /// </summary>
    /// <seealso cref="Content.Shared._KS14.Mirror.KsMirrorReflectorComponent"/>
    [DataField("ksReflectivity")]
    public float KsReflectivity = 0.2f;
}
