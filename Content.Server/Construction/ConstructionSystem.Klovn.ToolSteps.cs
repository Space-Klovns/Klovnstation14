using Content.Shared.Construction;
using Content.Shared.Construction.Steps;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Kitchen.Components;
using Content.Shared.Tools;
using Robust.Shared.Prototypes;

namespace Content.Server.Construction;

public sealed partial class ConstructionSystem
{
    /// <summary>
    ///     Whether <paramref name="usedUid"/> does <paramref name="step"/>: as a tool with one of the qualities it takes,
    ///         or, if it takes anything sharp (<see cref="ToolConstructionGraphStep.KsSharp"/>), as a sharp thing.
    /// </summary>
    /// <param name="quality">The quality it does the step with, or null for a sharp thing that isn't such a tool.</param>
    private bool KsCanDoToolStep(ToolConstructionGraphStep step, EntityUid usedUid, out ProtoId<ToolQualityPrototype>? quality)
    {
        foreach (var stepQuality in step.KsAllTools())
        {
            if (!_toolSystem.HasQuality(usedUid, stepQuality))
                continue;

            quality = stepQuality;
            return true;
        }

        quality = null;
        return step.KsSharp && HasComp<SharpComponent>(usedUid);
    }

    /// <summary>
    ///     Starts <paramref name="step"/>'s do-after: as a tool use with <paramref name="quality"/>, or, for a sharp
    ///         thing that is no tool, a plain one that breaks the same way.
    /// </summary>
    private bool KsStartToolStep(ToolConstructionGraphStep step, InteractUsingEvent interactUsing, EntityUid uid, ProtoId<ToolQualityPrototype>? quality, out DoAfterId? doAfter)
    {
        var doAfterEv = new ConstructionInteractDoAfterEvent(EntityManager, interactUsing) { KsStartedStep = step };

        if (quality is { } toolQuality)
        {
            return _toolSystem.UseTool(
                interactUsing.Used,
                interactUsing.User,
                uid,
                TimeSpan.FromSeconds(step.DoAfter),
                [toolQuality],
                doAfterEv,
                out doAfter,
                step.Fuel);
        }

        var doAfterArgs = new DoAfterArgs(EntityManager, interactUsing.User, step.DoAfter, doAfterEv, uid, uid, interactUsing.Used)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
        };

        return _doAfterSystem.TryStartDoAfter(doAfterArgs, out doAfter);
    }
}
