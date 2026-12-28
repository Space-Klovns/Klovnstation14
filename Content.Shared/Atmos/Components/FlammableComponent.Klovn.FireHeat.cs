namespace Content.Shared.Atmos.Components;

public sealed partial class FlammableComponent
{
    /// <summary>
    /// Joules of heat per second added to a burning entity's temperature, per fire stack.
    /// Upstream hardcodes this as 37500; ours is lower (3900, tripled along with theirs to 11700, then doubled). Burning is meant to be most of the heat a fire puts into someone, but slowly.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public float HeatPerFireStack = 23400f;
}
