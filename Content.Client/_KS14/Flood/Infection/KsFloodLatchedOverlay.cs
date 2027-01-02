using System.Numerics;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Closes a throbbing sickly ring in on the view of a latched host, which floods it with red at every bite.
/// </summary>
public sealed partial class KsFloodLatchedOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> CircleMaskShader = "GradientCircleMask";

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly ShaderInstance _shader;
    private float _bite;

    public KsFloodLatchedOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _prototypeManager.Index(CircleMaskShader).InstanceUnique();
    }

    protected override void DisposeBehavior()
    {
        base.DisposeBehavior();
        _shader.Dispose();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (Content.Client._KS14.Portal.KsPortalRenderSystem.PassActive ||
            !_entityManager.TryGetComponent(_playerManager.LocalEntity, out EyeComponent? eyeComponent) ||
            args.Viewport.Eye != eyeComponent.Eye)
            return false;

        // Only removed by its system's shutdown, so the system is there.
        return _entityManager.System<KsFloodLatchedOverlaySystem>().TryGetVision(out _bite);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var width = (float)args.ViewportBounds.Width;
        var pulse = _configurationManager.GetCVar(CCVars.ReducedMotion)
            ? 0f
            : MathF.Abs(MathF.Sin((float)_gameTiming.RealTime.TotalSeconds * 4f));

        // Radii are in screen pixels. A bite pulls the whole ring inwards.
        var outerRadius = width * (0.6f - 0.25f * _bite);
        var innerRadius = width * (0.25f - 0.2f * _bite);

        _shader.SetParameter("time", pulse);
        _shader.SetParameter("color", Vector3.Lerp(new Vector3(0.35f, 0f, 0.1f), new Vector3(0.9f, 0f, 0f), _bite));
        _shader.SetParameter("darknessAlphaOuter", 0.8f + 0.15f * _bite);
        _shader.SetParameter("outerCircleRadius", outerRadius);
        _shader.SetParameter("outerCircleMaxRadius", outerRadius + 0.1f * width);
        _shader.SetParameter("innerCircleRadius", innerRadius);
        _shader.SetParameter("innerCircleMaxRadius", innerRadius + 0.04f * width);

        args.WorldHandle.UseShader(_shader);
        args.WorldHandle.DrawRect(args.WorldAABB, Color.White);
        args.WorldHandle.UseShader(null);
    }
}
