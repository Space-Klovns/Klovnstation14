using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     How hard a storage squashes when it is opened or something goes in or out of it, from 0 (not at all) to 1 (the
    ///         full squash). Read by the client only, as each squash starts.
    /// </summary>
    public static readonly CVarDef<float> StorageSquish =
        CVarDef.Create("klovn.storage.squish", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
