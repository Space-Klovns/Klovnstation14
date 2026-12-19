using Content.Client._KS14.Tgui.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._KS14.Mapping;

/// <summary>
/// A visibility toggle: a tgui button that is green with an open eye while on, plain with a crossed eye while off. The
/// controller drives <see cref="BaseButton.Pressed"/> and <see cref="BaseButton.Disabled"/>; the look follows them.
/// A button disabled because a group above it is off is dimmed by the tgui sheet in both states (dim green or dim grey),
/// and says which group it is waiting on in its tooltip.
/// </summary>
public sealed class KsMappingVisibilityButton : KsTguiButton
{
    private KsMappingVisibilityButton? _parentToggle;

    // The base constructors already report draw mode changes, before KsTguiButton has made its icon.
    private readonly bool _constructed;

    private const float DisabledOpacity = 0.45f;

    public KsMappingVisibilityButton()
    {
        ToggleMode = true;
        Fluid = true;
        TooltipSupplier = _ => MakeDisabledTooltip();
        _constructed = true;
        UpdateLook();
    }

    /// <summary>
    /// The group this toggle sits under, if any. Only used to name the group in the tooltip.
    /// </summary>
    public KsMappingVisibilityButton? ParentToggle
    {
        get => _parentToggle;
        set => _parentToggle = value;
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        if (_constructed)
            UpdateLook();
    }

    private void UpdateLook()
    {
        Selected = Pressed;
        Icon = Pressed ? KsTguiIcons.Eye : KsTguiIcons.EyeSlash;

        // Disabled (a group above is off): fade the whole button, face, icon and text, over what the sheet already dims.
        Modulate = Robust.Shared.Maths.Color.White.WithAlpha(Disabled ? DisabledOpacity : 1f);
    }

    /// <summary>
    /// The nearest group above this one that is off, which is what disables this toggle.
    /// </summary>
    private Control? MakeDisabledTooltip()
    {
        if (!Disabled)
            return null;

        for (var group = _parentToggle; group != null; group = group._parentToggle)
        {
            if (group.Pressed)
                continue;

            return new Tooltip
            {
                Text = Loc.GetString("ks-mapping-visibility-disabled-tooltip", ("group", group.Text ?? string.Empty)),
            };
        }

        return null;
    }
}
