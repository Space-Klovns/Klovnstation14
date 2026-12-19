using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Integrity;

/// <summary>
///     Extra names for the client's direct type lookup, beside the ones built into it. They are data, cheap to
///         change per release, and a private module can add them without the public history announcing each
///         change.
/// </summary>
[Prototype]
public sealed partial class KsIntegritySignaturePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Assembly-qualified names of types that only a patched client can resolve, such as
    ///         <c>HarmonyLib.Harmony, 0Harmony</c>.
    /// </summary>
    [DataField]
    public List<string> TypeNames = new();
}
