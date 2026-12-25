using Content.Shared.Atmos.Piping.Binary.Components;

namespace Content.Shared.Atmos.Piping.Binary.Systems;

public abstract partial class SharedGasVolumePumpSystem
{
    /// <summary>
    ///     Sets the volume the pump moves a second, up to the pump's own maximum.
    /// </summary>
    public void KsSetTransferRate(Entity<GasVolumePumpComponent> entity, float transferRate)
    {
        if (!float.IsFinite(transferRate))
            return;

        entity.Comp.TransferRate = Math.Clamp(transferRate, 0f, entity.Comp.MaxTransferRate);
        Dirty(entity);
        UpdateUi(entity);
    }

    public void KsSetEnabled(Entity<GasVolumePumpComponent> entity, bool enabled)
    {
        entity.Comp.Enabled = enabled;
        Dirty(entity);
        UpdateUi(entity);
        UpdateAppearance(entity.Owner, entity.Comp);
    }
}
