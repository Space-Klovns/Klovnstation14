using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Milliseconds per biome per tick that chunk generation may spend on chunks other than the ones
    ///         players stand in. Chunks over budget wait for a later tick, nearest to a player first; at least
    ///         one chunk is generated per tick, and the chunk under a player is always generated at once. Unloading
    ///         chunks out of range gets its own budget of the same size.
    ///         Zero or less turns the budget off.
    /// </summary>
    public static readonly CVarDef<float> BiomeChunkLoadBudgetMs =
        CVarDef.Create("klovn.biome.chunk_load_budget_ms", 2f, CVar.SERVERONLY);
}
