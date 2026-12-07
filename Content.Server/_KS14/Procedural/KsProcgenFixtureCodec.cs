using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;

namespace Content.Server._KS14.Procedural;

/// <summary>Outside native grid-save omission, this exact codec loads ID-to-Fixture mappings.</summary>
internal static class KsProcgenFixtureCodec
{
    internal static bool Matches(Type type, Type? codec) =>
        type == typeof(Dictionary<string, Fixture>) && codec == typeof(FixtureSerializer);
}
