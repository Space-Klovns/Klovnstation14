using System.Numerics;
using Content.Client.Resources;
using Content.Shared.Wires;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Windows.Wires;

/// <summary>
///     A status light on the wire panel, then its name: the stock panel's light (a dim base under a soft lit glow), with the
///         blinking eased through every frame so it fades rather than steps.
/// </summary>
public sealed class KsTguiStatusLight : BoxContainer
{
    private const string TextureOff = "/Textures/Interface/WireHacking/light_off_base.svg.96dpi.png";
    private const string TextureOn = "/Textures/Interface/WireHacking/light_on_base.svg.96dpi.png";

    // The stock light's lit glow.
    private const float LitAlpha = 0.4f;

    private readonly StatusLightState _state;
    private readonly TextureRect _lit;
    private TimeSpan _time;

    public KsTguiStatusLight(StatusLightData data, IResourceCache resourceCache)
    {
        _state = data.State;
        Orientation = LayoutOrientation.Horizontal;
        SeparationOverride = 4;

        // The stock light's dim base: its colour at half the brightness.
        var hsv = Color.ToHsv(data.Color);
        hsv.Z /= 2;
        var dimColor = Color.FromHsv(hsv);

        _lit = new TextureRect
        {
            Texture = resourceCache.GetTexture(TextureOn),
            Stretch = TextureRect.StretchMode.KeepCentered,
            ModulateSelfOverride = data.Color.WithAlpha(LitAlpha),
        };

        AddChild(new Control
        {
            SetSize = new Vector2(20f, 20f),
            VerticalAlignment = VAlignment.Center,
            Children =
            {
                new TextureRect
                {
                    Texture = resourceCache.GetTexture(TextureOff),
                    Stretch = TextureRect.StretchMode.KeepCentered,
                    ModulateSelfOverride = dimColor,
                },
                _lit,
            },
        });
        AddChild(new Label
        {
            Text = data.Text,
            VerticalAlignment = VAlignment.Center,
            StyleClasses = { KsTguiSheetlet.StyleClassLabelKey },
        });

        UpdateLit();
    }

    /// <summary>
    ///     How lit a light in this state is, <paramref name="time"/> after it appeared: the stock panel's keyframes.
    /// </summary>
    public static float Brightness(StatusLightState state, TimeSpan time)
    {
        var seconds = (float) time.TotalSeconds;
        switch (state)
        {
            case StatusLightState.On:
                return 1f;
            case StatusLightState.BlinkingFast:
            {
                // Out over 0.1s and back over 0.1s.
                var phase = seconds % 0.2f;
                return MathF.Abs(phase - 0.1f) / 0.1f;
            }
            case StatusLightState.BlinkingSlow:
            {
                // On for 0.3s, out over 0.1s, off for 0.3s, back over 0.1s.
                var phase = seconds % 0.8f;
                return phase switch
                {
                    < 0.3f => 1f,
                    < 0.4f => 1f - (phase - 0.3f) / 0.1f,
                    < 0.7f => 0f,
                    _ => (phase - 0.7f) / 0.1f,
                };
            }
            default:
                return 0f;
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_state is StatusLightState.BlinkingFast or StatusLightState.BlinkingSlow)
        {
            _time += TimeSpan.FromSeconds(args.DeltaSeconds);
            UpdateLit();
        }
    }

    private void UpdateLit()
    {
        var brightness = Brightness(_state, _time);
        _lit.Visible = brightness > 0f;
        _lit.Modulate = Color.White.WithAlpha(brightness);
    }
}
