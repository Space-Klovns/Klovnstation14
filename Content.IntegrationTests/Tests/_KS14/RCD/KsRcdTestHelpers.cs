#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared.Atmos.Components;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.Verbs;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Rcd;

/// <summary>
///     Shared setup for tests that drive an RPD or RPLD: picking a recipe, switching its layer mode and finding layer variants.
///         Every method touches the entity world, so call it from the game thread (<c>WaitPost</c>).
/// </summary>
public static class KsRcdTestHelpers
{
    /// <summary>
    ///     The recipe the RCD offers for the given entity prototype.
    /// </summary>
    public static ProtoId<RCDPrototype> FindRecipe(IEntityManager entMan, IPrototypeManager protoMan, EntityUid rcdUid, EntProtoId prototype)
    {
        var component = entMan.GetComponent<RCDComponent>(rcdUid);
        return component.AvailablePrototypes.Single(id => protoMan.Index(id).Prototype == prototype.Id);
    }

    /// <summary>
    ///     Selects the recipe, as the radial menu does.
    /// </summary>
    public static void SelectRecipe(IEntityManager entMan, EntityUid rcdUid, ProtoId<RCDPrototype> recipe)
    {
        entMan.EventBus.RaiseLocalEvent(rcdUid, new RCDSystemMessage(recipe));
    }

    /// <summary>
    ///     Cycles the RCD's layer mode with its own switch-mode verb until it reaches <paramref name="targetMode"/>.
    /// </summary>
    public static void SwitchToMode(IEntityManager entMan, EntityUid userUid, EntityUid rcdUid, RpdMode targetMode)
    {
        var component = entMan.GetComponent<RCDComponent>(rcdUid);
        for (var step = 0; step < 4 && component.CurrentMode != targetMode; step++)
        {
            var verbEvent = new GetVerbsEvent<UtilityVerb>(
                userUid, rcdUid, null, null,
                canInteract: true, canComplexInteract: true, canAccess: true,
                new List<VerbCategory>());
            entMan.EventBus.RaiseLocalEvent(rcdUid, verbEvent, true);
            Assert.That(verbEvent.Verbs, Is.Not.Empty, "The RCD has no switch-mode verb.");
            verbEvent.Verbs.First().Act!.Invoke();
        }

        Assert.That(component.CurrentMode, Is.EqualTo(targetMode), "Could not switch the RCD to the target mode.");
    }

    /// <summary>
    ///     The RCD mode that builds on the given layer.
    /// </summary>
    public static RpdMode ModeForLayer(AtmosPipeLayer layer) => layer switch
    {
        AtmosPipeLayer.Primary => RpdMode.Primary,
        AtmosPipeLayer.Secondary => RpdMode.Secondary,
        _ => RpdMode.Tertiary,
    };

    /// <summary>
    ///     The prototype a layered device uses on the given layer, from its variant collection.
    /// </summary>
    public static EntProtoId GetLayerVariant(IPrototypeManager protoMan, EntProtoId device, AtmosPipeLayer layer)
    {
        Assert.That(protoMan.TryGetVariantCollection<EntityPrototype>(protoMan.Index(device), out var variants),
            $"{device} has no layer variants.");
        Assert.That((int)layer, Is.LessThan(variants!.Count), $"{device} has no variant for the {layer} layer.");
        return new EntProtoId(variants[(int)layer].Id);
    }
}
