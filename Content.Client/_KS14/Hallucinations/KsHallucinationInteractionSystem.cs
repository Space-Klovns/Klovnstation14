using Content.Client._KS14.ThrowMode;
using Content.Client.Interaction;
using Content.Client.UserInterface.Systems.Actions;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Input;
using Content.Shared.Interaction;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using static Robust.Shared.Input.Binding.PointerInputCmdHandler;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     Keeps input on a figure only this player sees from going anywhere: the server has nothing to act on.
///         Using, activating or pulling one can make it vanish instead. Attacks and targeted actions are not input on
///         the figure, and pass through it elsewhere.
/// </summary>
public sealed partial class KsHallucinationInteractionSystem : EntitySystem
{
    [Dependency] private KsFigureHallucinationSystem _figureSystem = default!;
    [Dependency] private EntityQuery<KsPrivateFigureComponent> _figureQuery = default!;

    /// <summary>
    ///     Keys whose press was kept back, so that their release is too.
    /// </summary>
    private readonly HashSet<BoundKeyFunction> _keptBack = new();

    public override void Initialize()
    {
        base.Initialize();

        var builder = CommandBinds.Builder;
        foreach (var function in new[]
                 {
                     EngineKeyFunctions.Use,
                     ContentKeyFunctions.AltActivateItemInWorld,
                     ContentKeyFunctions.ActivateItemInWorld,
                     ContentKeyFunctions.TryPullObject,
                 })
        {
            // Throwing and picking an action's target go at a spot, figure or not, so both keep coming first.
            builder.Bind(new CommandBind(function,
                new PointerInputCmdHandler((in PointerInputCmdArgs args) => OnInput(function, args),
                    ignoreUp: false,
                    outsidePrediction: true),
                before: [typeof(SharedInteractionSystem), typeof(DragDropSystem)],
                after: [typeof(KsThrowModeInputSystem), typeof(ActionUIController)]));
        }

        builder.Register<KsHallucinationInteractionSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<KsHallucinationInteractionSystem>();
    }

    private bool OnInput(BoundKeyFunction function, in PointerInputCmdArgs args)
    {
        if (args.State != BoundKeyState.Down)
            return _keptBack.Remove(function);

        _keptBack.Remove(function);

        if (!IsClientSide(args.EntityUid) || !_figureQuery.TryGetComponent(args.EntityUid, out var figureComponent))
            return false;

        if (figureComponent.VanishOnTouch)
            _figureSystem.Vanish(args.EntityUid);

        _keptBack.Add(function);
        return true;
    }
}
