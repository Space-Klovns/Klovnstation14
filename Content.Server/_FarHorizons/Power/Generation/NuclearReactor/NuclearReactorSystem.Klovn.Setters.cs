using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;

namespace Content.Server._FarHorizons.Power.Generation.FissionGenerator;

public sealed partial class NuclearReactorSystem
{
    /// <summary>
    ///     How far the control rods can be set to go in.
    /// </summary>
    private const float KsMaxControlRodInsertion = 2f;

    public void KsSetControlRodInsertion(Entity<NuclearReactorComponent> entity, float insertion)
    {
        if (!float.IsFinite(insertion))
            return;

        entity.Comp.ControlRodInsertion = Math.Clamp(insertion, 0f, KsMaxControlRodInsertion);
        UpdateUI(entity.Owner, entity.Comp);
    }
}
