namespace Content.Shared.Atmos.Monitor;

public sealed partial class AtmosSensorData
{
    /// <summary>
    ///     Moles of reagent vapor in the air: the "fumes" an air alarm shows, without saying of what. Not counted in
    ///         <see cref="TotalMoles"/>.
    /// </summary>
    public float KsVaporMoles { get; init; }

    /// <summary>
    ///     The vapor's share of everything in the air, from 0 to 1.
    /// </summary>
    public float KsVaporFraction => KsVaporMoles > 0f ? KsVaporMoles / (TotalMoles + KsVaporMoles) : 0f;
}
