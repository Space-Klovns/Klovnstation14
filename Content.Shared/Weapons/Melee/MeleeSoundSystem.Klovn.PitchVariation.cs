using Robust.Shared.Audio;

namespace Content.Shared.Weapons.Melee;

public sealed partial class MeleeSoundSystem
{
    /// <summary>
    /// The pitch variation a hit sound plays with: a sound that declares more than the default keeps it.
    /// </summary>
    public static float KsGetPitchVariation(SoundSpecifier sound)
        => MathF.Max(sound.Params.Variation ?? 0f, DamagePitchVariation);
}
