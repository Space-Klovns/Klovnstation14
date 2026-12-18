using Robust.Shared.Audio;

namespace Content.Shared.Materials;

public sealed partial class MaterialReclaimerComponent
{
    /// <summary>
    ///     Played instead of <see cref="Sound"/> when what is being reclaimed is a mob. Falls back to <see cref="Sound"/>
    ///         when unset.
    /// </summary>
    [DataField]
    public SoundSpecifier? MobSound;
}
