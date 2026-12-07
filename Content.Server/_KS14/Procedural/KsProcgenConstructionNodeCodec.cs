using Content.Shared.Construction;
using Content.Shared.Construction.Serialization;

namespace Content.Server._KS14.Procedural;

/// <summary>Exact content codec whose mapping read/write forwards to the ordinary node definition.</summary>
internal static class KsProcgenConstructionNodeCodec
{
    internal static bool Matches(Type type, Type? codec) =>
        type == typeof(IGraphNodeEntity) && codec == typeof(GraphNodeEntitySerializer);
}
