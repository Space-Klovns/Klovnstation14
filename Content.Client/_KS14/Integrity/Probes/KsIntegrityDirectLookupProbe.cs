using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity.Probes;

/// <summary>
///     C1. Asks the runtime for types of known patching libraries by name. The reference launcher hooks the
///         lookups on <c>Assembly</c>; the static lookup on <c>Type</c> is expected to resolve past them.
/// </summary>
/// <remarks>
///     Unverified against a patched client: if the launcher's hooks do catch this lookup, the probe never fires
///         and costs nothing. A type that does resolve is taken as definitive, since none of these libraries
///         ships with the engine or this game.
/// </remarks>
internal sealed class KsIntegrityDirectLookupProbe : KsIntegrityProbe
{
    public override KsIntegrityProbeId Id => KsIntegrityProbeId.DirectTypeLookup;

    // Once per session, and when asked: a lookup that fails makes the runtime search for the assembly, which
    // is slow.
    public override KsIntegrityCadence Cadence => KsIntegrityCadence.Startup;

    public override IEnumerable<bool> RunSliced(KsIntegrityProbeContext context)
    {
        foreach (var typeName in context.PatcherTypeNames)
        {
            Type? resolved;
            try
            {
                resolved = context.Surface.ResolveType(typeName);
            }
            catch (Exception exception)
            {
                // A lookup that throws is a failed lookup. Type.GetType can throw exception types content
                // cannot name, so this catches everything.
                context.CheckException(exception);
                resolved = null;
            }

            if (resolved != null)
            {
                context.Report(Id,
                    KsIntegrityFindingCode.PatcherTypeResolved,
                    KsIntegritySeverity.Definitive,
                    typeName);
            }

            yield return true;
        }
    }
}
