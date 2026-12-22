using Content.Client.Stylesheets.Palette;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.ConstructionEdgeDialogue;

/// <summary>
///     The radial menu of what can be done next to something under construction, as surgery's steps, from the server's
///         <see cref="KsConstructionEdgeMenuState"/>. Options in no group come first; those in a group, as a body part,
///         sit in a ring behind its button. The edge already under way is highlighted, and the menu opens at the
///         group the server names, as the body part just worked on.
/// </summary>
[UsedImplicitly]
public sealed class KsConstructionEdgeMenuBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private SimpleRadialMenu? _menu;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<SimpleRadialMenu>();
        _menu.Track(Owner);
        _menu.OpenOverMouseScreenPosition();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (_menu == null || state is not KsConstructionEdgeMenuState menuState)
            return;

        var buttons = new List<RadialMenuOptionBase>();
        var grouped = new Dictionary<string, List<RadialMenuOptionBase>>();

        foreach (var option in menuState.Options)
        {
            var button = CreateButton(option);

            if (option.Group is { } group)
            {
                if (!grouped.TryGetValue(group, out var groupButtons))
                    grouped[group] = groupButtons = new List<RadialMenuOptionBase>();

                groupButtons.Add(button);
                continue;
            }

            buttons.Add(button);
        }

        string? openGroupLabel = null;
        foreach (var group in menuState.Groups)
        {
            if (!grouped.TryGetValue(group.Id, out var groupButtons))
                continue;

            var label = Loc.GetString(group.Label);
            if (group.Id == menuState.OpenGroup)
                openGroupLabel = label;

            buttons.Add(new RadialMenuNestedLayerOption(groupButtons)
            {
                IconSpecifier = RadialMenuIconSpecifier.With(group.Icon),
                ToolTip = label,
            });
        }

        _menu.SetButtons(buttons);

        if (openGroupLabel != null)
            OpenLayer(_menu, openGroupLabel);
    }

    /// <summary>
    ///     Opens the ring behind the group button labelled <paramref name="label"/>, as the body part just worked on.
    ///         The menu keeps no ids for its buttons, so they are told apart by their labels.
    /// </summary>
    private static void OpenLayer(RadialMenu menu, string label)
    {
        foreach (var button in Descendants(menu))
        {
            if (button is RadialMenuButton { TargetLayer: { } layer } && button.ToolTip == label)
            {
                menu.TryToMoveToNewLayer(layer);
                return;
            }
        }
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (var child in control.Children)
        {
            yield return child;

            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private RadialMenuActionOption<string> CreateButton(KsConstructionEdgeMenuOption option)
    {
        var itemUid = EntMan.GetEntity(option.Item);
        var label = option.Part is { } part
            ? Loc.GetString(option.Label, ("item", itemUid ?? EntityUid.Invalid), ("part", Loc.GetString(part)))
            : Loc.GetString(option.Label);

        RadialMenuIconSpecifier? icon;
        if (option.Icon is { } sprite)
            icon = RadialMenuIconSpecifier.With(sprite);
        else if (option.IconPrototype is { } prototype)
            icon = RadialMenuIconSpecifier.With(prototype);
        else
            icon = RadialMenuIconSpecifier.With(EntMan.GetEntity(option.IconEntity) ?? itemUid);

        return new RadialMenuActionOption<string>(Select, option.Id)
        {
            IconSpecifier = icon,
            ToolTip = label,
            BackgroundColor = option.InProgress ? Palettes.Green.Element.WithAlpha(128) : null,
        };
    }

    // Predicted, so what other systems offer, as inserting what is held, starts at once. The menu closing as it is
    // picked is a predicted event too, sent after this one, so the server handles the pick first.
    private void Select(string id)
    {
        SendPredictedMessage(new KsConstructionEdgeMenuSelectMessage(id));
    }
}
