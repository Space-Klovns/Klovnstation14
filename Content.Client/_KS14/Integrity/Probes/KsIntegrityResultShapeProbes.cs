using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity.Probes;

// A. Result shape.
//
// A hook that filters a result has to build a new object to return. The reference launcher's shared postfix does
// so on every call, even when it removed nothing. The new object differs from the engine's in type or identity.

/// <summary>
///     A1. The engine returns its own assembly list, so two reads are one object. A filter returns a fresh array
///         each time.
/// </summary>
internal sealed class KsIntegrityAssemblyListIdentityProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.AssemblyListIdentity;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Frequent;

    protected override void Run(KsIntegrityProbeContext context)
    {
        var first = context.Surface.GetAssemblyList();
        var second = context.Surface.GetAssemblyList();

        if (!ReferenceEquals(first, second))
        {
            context.Report(Id,
                KsIntegrityFindingCode.ResultNotSameObject,
                KsIntegritySeverity.Definitive,
                first.GetType().FullName);
        }

        if (first.GetType() != KsIntegrityBaseline.AssemblyListType)
        {
            context.Report(Id,
                KsIntegrityFindingCode.ResultTypeUnexpected,
                KsIntegritySeverity.Definitive,
                first.GetType().FullName);
        }
    }
}

/// <summary>
///     A2. The engine returns its cache of all types as it is. A filter returns a list it built.
/// </summary>
internal sealed class KsIntegrityAllTypesResultTypeProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.AllTypesResultType;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Frequent;

    protected override void Run(KsIntegrityProbeContext context)
    {
        var result = context.Surface.FindAllTypes();
        if (result.GetType() == KsIntegrityBaseline.AllTypesResultType)
            return;

        context.Report(Id,
            KsIntegrityFindingCode.ResultTypeUnexpected,
            KsIntegritySeverity.Definitive,
            result.GetType().FullName);
    }
}

/// <summary>
///     A3. The runtime returns an array of its own type class. A filter rebuilds it as a plain <c>Type[]</c>.
/// </summary>
internal sealed class KsIntegrityGetTypesArrayTypeProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.GetTypesArrayType;

    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup | KsIntegrityCadence.Frequent;

    protected override void Run(KsIntegrityProbeContext context)
    {
        var types = context.Surface.GetTypes(typeof(KsIntegrityGetTypesArrayTypeProbe).Assembly);
        var typeName = types.GetType().FullName;
        if (typeName == KsIntegrityBaseline.GetTypesArrayTypeName)
            return;

        context.Report(Id, KsIntegrityFindingCode.ResultTypeUnexpected, KsIntegritySeverity.Definitive, typeName);
    }
}
