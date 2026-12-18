using System.Linq;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared._KS14.Minigames;
using Content.Shared.Eui;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The lobby's player list: one row per member, with their choices (a dropdown on the viewer's own row, text on the
///         rest), and the host's transfer and kick buttons. The viewer's dropdowns live as long as the section, so a
///         state the server sends does not reset one the player has open.
/// </summary>
public sealed class KsMinigamePlayersSection : BoxContainer
{
    private readonly Action<EuiMessageBase> _send;
    private readonly KsTguiSection _section = new()
    {
        Title = Loc.GetString("ks-tgui-minigames-players-heading"),
        Fill = true,
        Scrollable = true,
        VerticalExpand = true,
    };
    private readonly Dictionary<string, KsMinigameOptionPicker> _ownPickers = new();
    private readonly BoxContainer _body = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly BoxContainer _notes = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };

    public KsMinigamePlayersSection(Action<EuiMessageBase> send)
    {
        _send = send;
        VerticalExpand = true;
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
        var options = lobby.Options.Where(state => state.Option.Scope == KsMinigameOptionScope.Player).Select(state => state.Option).ToList();
        _ownPickers.Keys.Where(id => options.All(option => option.Id != id)).ToList().ForEach(id => _ownPickers.Remove(id));

        var canChange = lobby.Phase == KsMinigamePhase.Gathering;
        var table = new KsTguiTable();
        table.AddChild(HeaderRow(options));
        foreach (var member in lobby.Members)
        {
            table.AddChild(MemberRow(lobby, member, options, canChange, isAdmin));
        }

        _body.AddChild(table);
        FillNotes(lobby, options);
        _body.AddChild(_notes);
    }

    private static KsTguiTableRow HeaderRow(List<KsMinigameOption> options)
    {
        var row = new KsTguiTableRow { Header = true };
        row.AddChild(new Label());
        row.AddChild(new Label { Text = Loc.GetString("ks-tgui-minigames-column-player"), HorizontalExpand = true });
        foreach (var option in options)
        {
            row.AddChild(new Label { Text = Loc.GetString(option.Label) });
        }

        row.AddChild(new Label());
        return row;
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

        row.AddChild(member.User == lobby.Host
            ? new KsTguiIcon { Glyph = KsTguiIcons.Crown, ToolTip = Loc.GetString("ks-tgui-minigames-host-tooltip") }
            : new Label());
        row.AddChild(new Label { Text = member.Name, HorizontalExpand = true });

        foreach (var option in options)
        {
            var value = member.Choices.GetValueOrDefault(option.Id);
            row.AddChild(isYou ? OwnPicker(option, value, canChange) : new Label { Text = KsMinigameOptionPicker.ChoiceName(option, value) });
        }

        row.AddChild(ActionCell(lobby, member, isYou, canChange, isAdmin));
        return row;
    }

    private KsMinigameOptionPicker OwnPicker(KsMinigameOption option, string? value, bool enabled)
    {
        if (!_ownPickers.TryGetValue(option.Id, out var picker))
        {
            picker = new KsMinigameOptionPicker(showDescription: false);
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
            ConfirmText = Loc.GetString("ks-tgui-minigames-confirm"),
            ToolTip = Loc.GetString("ks-tgui-minigames-kick"),
        };
        kick.Confirmed += () => _send(new KsMinigamesKickMessage(user));
        return kick;
    }

    /// <summary>The description of what the viewer has chosen, under the table.</summary>
    private void FillNotes(KsMinigameLobbyDetail lobby, List<KsMinigameOption> options)
    {
        _notes.RemoveAllChildren();
        var own = lobby.Members.FirstOrDefault(member => member.User == lobby.You);
        if (own == null)
            return;

        foreach (var option in options)
        {
            var text = KsMinigameOptionPicker.Describe(option, own.Choices.GetValueOrDefault(option.Id));
            if (text == null)
                continue;

            var note = new RichTextLabel { HorizontalExpand = true, Margin = new Thickness(0f, 6f, 0f, 0f) };
            note.SetMessage(FormattedMessage.FromUnformatted(text), defaultColor: KsTguiPalettes.Label);
            _notes.AddChild(note);
        }
    }
}
