using Content.Shared._KS14.Light;
using Robust.Server.GameObjects;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Alarms taking over lights: a tripwire turning the lights around it red, the purge turning the whole facility red.
///         Each holder sets the look it wants; the light shows the last one set, and goes back to its own colour and
///         energy when the last holder lets go. Only colour (of the light and its lamp sprite, by appearance) and energy change: a light that is out stays out.
/// </summary>
public sealed partial class KsAlarmLightSystem : EntitySystem
{
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private EntityQuery<KsAlarmLitComponent> _alarmLitQuery = default!;
    [Dependency] private EntityQuery<PointLightComponent> _pointLightQuery = default!;

    /// <summary>
    ///     <paramref name="holderUid"/> holds the light in <paramref name="look"/>. False if it has no light.
    /// </summary>
    public bool Hold(EntityUid lightUid, EntityUid holderUid, KsAlarmLightLook look)
    {
        if (!_pointLightQuery.TryComp(lightUid, out var pointLightComponent))
            return false;

        var alarmLitComponent = _alarmLitQuery.CompOrNull(lightUid);
        if (alarmLitComponent == null)
        {
            alarmLitComponent = AddComp<KsAlarmLitComponent>(lightUid);
            alarmLitComponent.OriginalColor = pointLightComponent.Color;
            alarmLitComponent.OriginalEnergy = pointLightComponent.Energy;
        }

        // A holder that sets its look again becomes the last.
        alarmLitComponent.Holders.RemoveAll(held => held.Holder == holderUid);
        alarmLitComponent.Holders.Add((holderUid, look));
        Apply((lightUid, alarmLitComponent, pointLightComponent), look);
        return true;
    }

    /// <summary>
    ///     Lets the light go from <paramref name="holderUid"/>: it takes the look of another holder, or its own back if
    ///         none is left.
    /// </summary>
    public void Release(EntityUid lightUid, EntityUid holderUid)
    {
        if (TerminatingOrDeleted(lightUid)
            || !_alarmLitQuery.TryComp(lightUid, out var alarmLitComponent)
            || alarmLitComponent.Holders.RemoveAll(held => held.Holder == holderUid) == 0)
            return;

        _pointLightQuery.TryComp(lightUid, out var pointLightComponent);
        if (alarmLitComponent.Holders.Count > 0)
        {
            // The last holder left is the one that set its look last.
            if (pointLightComponent != null)
                Apply((lightUid, alarmLitComponent, pointLightComponent), alarmLitComponent.Holders[^1].Look);

            return;
        }

        if (pointLightComponent != null)
        {
            _pointLightSystem.SetColor(lightUid, alarmLitComponent.OriginalColor, pointLightComponent);
            _pointLightSystem.SetEnergy(lightUid, alarmLitComponent.OriginalEnergy, pointLightComponent);
            _appearanceSystem.SetData(lightUid, KsAlarmLightVisuals.LampColor, alarmLitComponent.OriginalColor);
        }

        RemComp<KsAlarmLitComponent>(lightUid);
    }

    private void Apply(Entity<KsAlarmLitComponent, PointLightComponent> light, KsAlarmLightLook look)
    {
        _pointLightSystem.SetColor(light.Owner, look.Color, light.Comp2);
        _appearanceSystem.SetData(light.Owner, KsAlarmLightVisuals.LampColor, look.Color);
        _pointLightSystem.SetEnergy(light.Owner, light.Comp1.OriginalEnergy * look.EnergyFactor, light.Comp2);
    }
}
