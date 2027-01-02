using Content.Shared.Atmos.Components;

namespace Content.Shared.Atmos.EntitySystems;

public abstract partial class SharedGasPressurePumpSystem
{
    /// <summary>
    ///     Sets the pressure the pump fills its outlet to, within what the pump's window allows.
    /// </summary>
    public void KsSetTargetPressure(Entity<GasPressurePumpComponent> entity, float pressure)
    {
        if (!float.IsFinite(pressure))
            return;

        entity.Comp.TargetPressure = Math.Clamp(pressure, 0f, Atmospherics.MaxOutputPressure);
        Dirty(entity);
        UpdateUi(entity);
    }

    public void KsSetEnabled(Entity<GasPressurePumpComponent> entity, bool enabled)
    {
        entity.Comp.Enabled = enabled;
        Dirty(entity);
        UpdateAppearance((entity.Owner, entity.Comp));
        UpdateUi(entity);
    }
}
