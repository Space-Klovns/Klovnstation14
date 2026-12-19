using System.Linq;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Network;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The lobby's player list: one striped row per member, with their choices (a dropdown on the viewer's own row with
///         what it means under it, text on the rest), and the host's transfer and kick buttons. Every row is at least a
///         dropdown tall, with its text on the dropdown's middle, so the rows are evenly spaced. The viewer's dropdowns
///         live as long as the section, so a state the server sends does not reset one the player has open.
/// </summary>
public sealed class KsMinigamePlayersSection : BoxContainer
{
    /// <summary>With the tgui header class on a column header, so a rule that wants both can only be Baron's.</summary>
    public const string StyleClassHeaderLabel = "KsMinigameHeaderLabel";

    /// <summary>The height every member row has at least: a dropdown's, under tgui.</summary>
    public const float RowHeight = 22f;

    /// <summary>The width a choice's description wraps at, under its dropdown.</summary>
    public const float DescriptionWidth = 200f;

    private readonly Action<EuiMessageBase> _send;
    private readonly KsTguiSection _section = new()
    {
        Title = Loc.GetString("ks-tgui-minigames-players-heading"),
        VerticalExpand = true,
        HorizontalExpand = true,
    };
    private readonly Dictionary<string, KsMinigameOptionPicker> _ownPickers = new();
    private readonly BoxContainer _body = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };

    public KsMinigamePlayersSection(Action<EuiMessageBase> send)
    {
        _send = send;
        HorizontalExpand = true;
        _section.AddChild(_body);
        AddChild(_section);
    }

    public void SetState(KsMinigameLobbyDetail lobby, bool isAdmin)
    {
        // The dropdowns are reused, so take them out of the old rows before those are thrown away.
        foreach (var picker in _ownPickers.Values)
        {
            picker.Orphan();
        }

        _body.RemoveAllChildren();
        _body.HorizontalExpand = true;
        var options = lobby.Options.Where(state => state.Option.Scope == KsMinigameOptionScope.Player).Select(state => state.Option).ToList();
        _ownPickers.Keys.Where(id => options.All(option => option.Id != id)).ToList().ForEach(id => _ownPickers.Remove(id));

        var canChange = lobby.Phase == KsMinigamePhase.Gathering;
        var table = new KsTguiTable();
        table.AddChild(HeaderRow(options, canChange));
        foreach (var member in lobby.Members)
        {
            table.AddChild(MemberRow(lobby, member, options, canChange, isAdmin));
        }

        _body.AddChild(table);
    }

    private static KsTguiTableRow HeaderRow(List<KsMinigameOption> options, bool canChange)
    {
        var row = new KsTguiTableRow { Header = true };
        row.AddChild(new Label());
        if (canChange)
            row.AddChild(HeaderLabel(Loc.GetString("ks-tgui-minigames-column-ready"), expand: false));
        row.AddChild(HeaderLabel(Loc.GetString("ks-tgui-minigames-column-player"), expand: true));
        foreach (var option in options)
        {
            row.AddChild(HeaderLabel(Loc.GetString(option.Label), expand: false));
        }

        row.AddChild(new Label());
        return row;
    }

    /// <summary>A header cell's text. The class, not a font override, lets Baron give it its own bold font.</summary>
    private static Label HeaderLabel(string text, bool expand)
    {
        var label = new Label { Text = text, HorizontalExpand = expand };
        label.AddStyleClass(KsTguiSheetlet.StyleClassTableHeaderLabel);
        label.AddStyleClass(StyleClassHeaderLabel);
        return label;
    }

    private KsTguiTableRow MemberRow(
        KsMinigameLobbyDetail lobby,
        KsMinigameMemberEntry member,
        List<KsMinigameOption> options,
        bool canChange,
        bool isAdmin)
    {
        var isYou = member.User == lobby.You;
        var row = new KsTguiTableRow { Candystripe = true };

        row.AddChild(HostCell(member.User == lobby.Host));
        if (canChange)
            row.AddChild(ReadyCell(member.Ready));
        row.AddChild(new Label { Text = member.Name, HorizontalExpand = true });

        foreach (var option in options)
        {
            var value = member.Choices.GetValueOrDefault(option.Id);
            row.AddChild(isYou ? OwnPicker(option, value, canChange) : new Label { Text = KsMinigameOptionPicker.ChoiceName(option, value) });
        }

        row.AddChild(ActionCell(lobby, member, isYou, canChange, isAdmin));
        return row;
    }

    /// <summary>
    ///     The first cell: the host's crown, in a box a dropdown tall. Not text, so the row's baseline sits on its middle,
    ///         where a dropdown's text is.
    /// </summary>
    private static Control HostCell(bool isHost)
    {
        var cell = new Control { MinHeight = RowHeight, Margin = new Thickness(0f, 1f) };
        if (isHost)
        {
            cell.AddChild(new KsTguiIcon
            {
                Glyph = KsTguiIcons.Crown,
                ToolTip = Loc.GetString("ks-tgui-minigames-host-tooltip"),
                VerticalAlignment = VAlignment.Center,
            });
        }

        return cell;
    }

    /// <summary>A green check for a ready member; empty otherwise. In the same box as the crown, so the rows line up.</summary>
    private static Control ReadyCell(bool ready)
    {
        var cell = new Control { MinHeight = RowHeight, Margin = new Thickness(0f, 1f) };
        if (ready)
        {
            cell.AddChild(new KsTguiIcon
            {
                Glyph = KsTguiIcons.Check,
                ToolTip = Loc.GetString("ks-tgui-minigames-ready-tooltip"),
                IconColor = KsTguiPalettes.Good,
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Center,
            });
        }

        return cell;
    }

    private KsMinigameOptionPicker OwnPicker(KsMinigameOption option, string? value, bool enabled)
    {
        if (!_ownPickers.TryGetValue(option.Id, out var picker))
        {
            picker = new KsMinigameOptionPicker(showDescription: true, descriptionWidth: DescriptionWidth, expand: false);
            var optionId = option.Id;
            picker.Picked += picked => _send(new KsMinigamesSetChoiceMessage(optionId, picked));
            _ownPickers[option.Id] = picker;
        }

        picker.Update(option, value, enabled);
        return picker;
    }

    private Control ActionCell(KsMinigameLobbyDetail lobby, KsMinigameMemberEntry member, bool isYou, bool canChange, bool isAdmin)
    {
        var cell = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        var isHost = lobby.You == lobby.Host;
        if (isYou || !canChange)
            return cell;

        var user = member.User;
        if (isHost)
        {
            var transfer = new KsTguiButton
            {
                Icon = KsTguiIcons.Crown,
                Compact = true,
                ToolTip = Loc.GetString("ks-tgui-minigames-transfer-host"),
            };
            transfer.OnPressed += _ => _send(new KsMinigamesTransferHostMessage(user));
            cell.AddChild(transfer);
        }

        if (isHost || isAdmin)
            cell.AddChild(KickButton(user));

        return cell;
    }

    private KsTguiConfirmButton KickButton(NetUserId user)
    {
        var kick = new KsTguiConfirmButton
        {
            Icon = KsTguiIcons.Times,
            Compact = true,
            ReserveArmedWidth = false,
            ConfirmText = Loc.GetString("ks-tgui-minigames-confirm"),
            ToolTip = Loc.GetString("ks-tgui-minigames-kick"),
        };
        kick.Confirmed += () => _send(new KsMinigamesKickMessage(user));
        return kick;
    }
}
