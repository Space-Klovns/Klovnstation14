using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public static class KsCVarDefExtensions
{
    /// <returns><paramref name="value"/>, or the cvar's default if it was set to NaN or infinity.</returns>
    public static float KsFiniteOrDefault(this CVarDef<float> cvar, float value)
    {
        return float.IsFinite(value) ? value : cvar.DefaultValue;
    }
}
