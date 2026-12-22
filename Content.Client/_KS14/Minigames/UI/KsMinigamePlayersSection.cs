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
///         dropdown tall, with its text on the dropdown's middle, so the rows are evenly spaced. Each member's row lives as
///         long as they are in the lobby and is updated in place, so a state the server sends (someone else picking a
///         loadout, readying up) does not close a dropdown the player has open.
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
    private readonly BoxContainer _body = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private readonly Dictionary<NetUserId, MemberRow> _rows = new();
    private KsTguiTable? _table;
    private string? _columnsSignature;

    public KsMinigamePlayersSection(Action<EuiMessageBase> send)
    {
        _send = send;
        HorizontalExpand = true;
        _body.HorizontalExpand = true;
        _section.AddChild(_body);
        AddChild(_section);
    }

    /// <summary>
    ///     Brings the list up to date in place: rows are kept per member and only their contents change. The table is rebuilt
    ///         only when its columns do, since moving a dropdown out of the tree closes it and rebuilding a row would also
    ///         drop a half-confirmed kick.
    /// </summary>
    public void SetState(KsMinigameLobbyDetail lobby, bool isAdmin)
    {
        var options = lobby.Options.Where(state => state.Option.Scope == KsMinigameOptionScope.Player).Select(state => state.Option).ToList();
        var canChange = lobby.Phase == KsMinigamePhase.Gathering;

        var signature = string.Join('|', options.Select(option => $"{option.Id}={option.Label}")) + (canChange ? "|ready" : string.Empty);
        if (_table == null || signature != _columnsSignature)
        {
            _columnsSignature = signature;
            _rows.Clear();
            _body.RemoveAllChildren();
            _table = new KsTguiTable();
            _table.AddChild(HeaderRow(options, canChange));
            _body.AddChild(_table);
        }

        foreach (var user in _rows.Keys.Where(user => lobby.Members.All(member => member.User != user)).ToList())
        {
            _rows[user].Row.Orphan();
            _rows.Remove(user);
        }

        // The header is the table's first child; the members follow it in the lobby's order.
        for (var index = 0; index < lobby.Members.Count; index++)
        {
            var member = lobby.Members[index];
            if (!_rows.TryGetValue(member.User, out var row))
            {
                row = new MemberRow(this, member.User, member.User == lobby.You, options, canChange);
                _rows[member.User] = row;
                _table.AddChild(row.Row);
            }

            row.Update(lobby, member, options, isAdmin);
            row.Row.SetPositionInParent(index + 1);
        }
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

    /// <summary>
    ///     A cell holding one icon, shown or not, in a box a dropdown tall. Not text, so the row's baseline sits on its middle,
    ///         where a dropdown's text is.
    /// </summary>
    private static Control IconCell(KsTguiIcon icon)
    {
        var cell = new Control { MinHeight = RowHeight, Margin = new Thickness(0f, 1f) };
        icon.VerticalAlignment = VAlignment.Center;
        icon.Visible = false;
        cell.AddChild(icon);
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

    /// <summary>One member's row, kept for as long as they are in the lobby and the columns stay the same.</summary>
    private sealed class MemberRow
    {
        public readonly KsTguiTableRow Row = new() { Candystripe = true };

        private readonly KsMinigamePlayersSection _section;
        private readonly NetUserId _user;
        private readonly bool _isYou;
        private readonly bool _canChange;
        private readonly KsTguiIcon _crown = new()
        {
            Glyph = KsTguiIcons.Crown,
            ToolTip = Loc.GetString("ks-tgui-minigames-host-tooltip"),
        };
        private readonly KsTguiIcon _ready = new()
        {
            Glyph = KsTguiIcons.Check,
            ToolTip = Loc.GetString("ks-tgui-minigames-ready-tooltip"),
            IconColor = KsTguiPalettes.Good,
            HorizontalAlignment = HAlignment.Center,
        };
        private readonly Label _name = new() { HorizontalExpand = true };

        // One per player option, in column order: the viewer's own dropdowns on their row, text on everyone else's.
        private readonly List<KsMinigameOptionPicker> _pickers = new();
        private readonly List<Label> _choices = new();
        private readonly BoxContainer _actions = new() { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        private (bool Host, bool Admin)? _actionsFor;

        public MemberRow(KsMinigamePlayersSection section, NetUserId user, bool isYou, List<KsMinigameOption> options, bool canChange)
        {
            _section = section;
            _user = user;
            _isYou = isYou;
            _canChange = canChange;

            Row.AddChild(IconCell(_crown));
            if (canChange)
                Row.AddChild(IconCell(_ready));
            Row.AddChild(_name);

            foreach (var option in options)
            {
                if (isYou)
                {
                    var picker = new KsMinigameOptionPicker(showDescription: true, descriptionWidth: DescriptionWidth, expand: false);
                    var optionId = option.Id;
                    picker.Picked += picked => section._send(new KsMinigamesSetChoiceMessage(optionId, picked));
                    _pickers.Add(picker);
                    Row.AddChild(picker);
                }
                else
                {
                    var label = new Label();
                    _choices.Add(label);
                    Row.AddChild(label);
                }
            }

            Row.AddChild(_actions);
        }

        public void Update(KsMinigameLobbyDetail lobby, KsMinigameMemberEntry member, List<KsMinigameOption> options, bool isAdmin)
        {
            _crown.Visible = member.User == lobby.Host;
            _ready.Visible = member.Ready;
            _name.Text = member.Name;

            for (var index = 0; index < options.Count; index++)
            {
                var option = options[index];
                var value = member.Choices.GetValueOrDefault(option.Id);
                if (_isYou)
                    _pickers[index].Update(option, value, _canChange);
                else
                    _choices[index].Text = KsMinigameOptionPicker.ChoiceName(option, value);
            }

            UpdateActions(lobby.You == lobby.Host, isAdmin);
        }

        /// <summary>The host's transfer and kick buttons; rebuilt only when who may use them changes, so a kick being confirmed stays armed.</summary>
        private void UpdateActions(bool viewerIsHost, bool isAdmin)
        {
            if (_actionsFor == (viewerIsHost, isAdmin))
                return;

            _actionsFor = (viewerIsHost, isAdmin);
            _actions.RemoveAllChildren();
            if (_isYou || !_canChange)
                return;

            var user = _user;
            if (viewerIsHost)
            {
                var transfer = new KsTguiButton
                {
                    Icon = KsTguiIcons.Crown,
                    Compact = true,
                    ToolTip = Loc.GetString("ks-tgui-minigames-transfer-host"),
                };
                transfer.OnPressed += _ => _section._send(new KsMinigamesTransferHostMessage(user));
                _actions.AddChild(transfer);
            }

            if (viewerIsHost || isAdmin)
                _actions.AddChild(_section.KickButton(user));
        }
    }
}
