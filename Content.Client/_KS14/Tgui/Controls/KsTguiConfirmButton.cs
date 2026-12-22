using System.Numerics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     tgui's <c>Button.Confirm</c>: the first press arms it (it takes <see cref="ConfirmColor"/>,
///         <see cref="ConfirmIcon"/> and <see cref="ConfirmText"/>), the second raises <see cref="Confirmed"/> and puts it back.
///         A click anywhere else puts it back without confirming, as tgui's blur.
/// </summary>
/// <remarks>
///     It never takes keyboard focus: while a control holds the keyboard, the game's keybinds (movement, hotkeys) go to the
///         UI instead, so a button that kept it would leave the player unable to move after arming. A click anywhere else is
///         heard from the input manager's first-chance key event while it is armed, which the old version used keyboard focus
///         loss for.
/// </remarks>
public sealed partial class KsTguiConfirmButton : KsTguiButton
{
    [Dependency] private IInputManager _inputManager = default!;

    private bool _armed;
    private bool _listening;
    private string? _restText;
    private string? _restIcon;
    private KsTguiColor _restColor;

    public KsTguiConfirmButton()
    {
        IoCManager.InjectDependencies(this);

        EllipsisText = true; // tgui's default for Confirm
        OnPressed += _ => Press();
    }

    /// <summary>
    ///     Raised by the second press.
    /// </summary>
    public event Action? Confirmed;

    /// <summary>
    ///     Raised by the press that arms the button, once it is armed.
    /// </summary>
    public event Action? OnArmed;

    public KsTguiColor ConfirmColor { get; set; } = KsTguiColor.Bad;

    public string? ConfirmIcon { get; set; }

    public string ConfirmText { get; set; } = "Confirm?";

    public bool Armed => _armed;

    /// <summary>
    ///     Whether the resting button already takes the armed state's width. Off for an icon-only button at the end of a
    ///         row, which would otherwise rest as a long empty bar and has nothing beside it to shove.
    /// </summary>
    public bool ReserveArmedWidth { get; set; } = true;

    /// <summary>
    ///     The button keeps the room of the wider of its two states, so arming it never cuts the new text short or shoves
    ///         the buttons beside it.
    /// </summary>
    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        var measured = base.MeasureOverride(availableSize);
        if (!ReserveArmedWidth)
            return measured;

        var current = ContentWidth(FullText, Icon != null);
        var rest = _armed ? ContentWidth(_restText, _restIcon != null) : current;
        var armed = _armed ? current : ContentWidth(ConfirmText, ConfirmIcon != null);
        var extra = MathF.Max(0f, MathF.Max(rest, armed) - current);
        return new Vector2(measured.X + extra, measured.Y);
    }

    /// <summary>
    ///     What a press does: arms the button, or confirms when it is armed.
    /// </summary>
    public void Press()
    {
        if (_armed)
        {
            Disarm();
            Confirmed?.Invoke();
            return;
        }

        _armed = true;
        _restText = FullText;
        _restIcon = Icon;
        _restColor = Color;
        Color = ConfirmColor;
        Icon = ConfirmIcon;
        Text = ConfirmText;
        StartListening();
        OnArmed?.Invoke();
    }

    /// <summary>
    ///     Puts the button back to what it was.
    /// </summary>
    public void Disarm()
    {
        StopListening();

        if (!_armed)
            return;

        _armed = false;
        Color = _restColor;
        Icon = _restIcon;
        Text = _restText;
    }

    /// <summary>
    ///     While armed, the input manager's first-chance key event tells of every press; a mouse button that goes down anywhere
    ///         but on this button is the click-elsewhere tgui's blur, so it is put back. Its own click never gets here armed: the
    ///         press that arms it runs on the key up, after this very key has gone down.
    /// </summary>
    private void StartListening()
    {
        if (_listening)
            return;

        _listening = true;
        _inputManager.FirstChanceOnKeyEvent += OnGlobalKeyEvent;
    }

    private void StopListening()
    {
        if (!_listening)
            return;

        _listening = false;
        _inputManager.FirstChanceOnKeyEvent -= OnGlobalKeyEvent;
    }

    private void OnGlobalKeyEvent(KeyEventArgs keyEvent, KeyEventType type)
    {
        if (type != KeyEventType.Down || !keyEvent.Key.IsMouseKey())
            return;

        if (IsSelfOrAncestor(UserInterfaceManager.MouseGetControl(_inputManager.MouseScreenPosition), this))
            return;

        Disarm();
    }

    private static bool IsSelfOrAncestor(Control? control, Control self)
    {
        for (var current = control; current != null; current = current.Parent)
        {
            if (current == self)
                return true;
        }

        return false;
    }

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Disarm();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);

        if (!newVisible)
            Disarm();
    }
}
