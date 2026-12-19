using Content.Client._KS14.Tgui.Controls;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     Asked when the mapper saves on a level that is part of a stack: save this map alone, or every level in one file.
/// </summary>
public sealed class KsZLevelMappingSaveChoiceWindow : DefaultWindow
{
    public KsZLevelMappingSaveChoiceWindow(int stackSize)
    {
        Title = Loc.GetString("ks-zlevel-mapping-save-choice-title");
        Resizable = false;
        MinWidth = 340;

        var thisLevelButton = new KsTguiButton { Text = Loc.GetString("ks-zlevel-mapping-save-choice-level") };
        var stackButton = new KsTguiButton
        {
            Text = Loc.GetString("ks-zlevel-mapping-save-choice-stack", ("count", stackSize)),
        };
        var cancelButton = new KsTguiButton { Text = Loc.GetString("ks-zlevel-mapping-save-choice-cancel") };

        thisLevelButton.OnPressed += _ => Choose(thisLevel: true);
        stackButton.OnPressed += _ => Choose(thisLevel: false);
        cancelButton.OnPressed += _ => Close();

        Contents.AddChild(new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 6,
            Margin = new Thickness(6),
            Children =
            {
                new Label { Text = Loc.GetString("ks-zlevel-mapping-save-choice-prompt", ("count", stackSize)) },
                thisLevelButton,
                stackButton,
                cancelButton,
            },
        });
    }

    /// <summary>
    ///     The mapper picked a save: this map alone (true) or the whole stack (false).
    /// </summary>
    public event Action<bool>? Chosen;

    private void Choose(bool thisLevel)
    {
        Close();
        Chosen?.Invoke(thisLevel);
    }
}
