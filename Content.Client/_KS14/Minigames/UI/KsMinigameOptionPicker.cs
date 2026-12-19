using System.Linq;
using Content.Client._KS14.Tgui;
using Content.Shared._KS14.Minigames;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     One minigame option as a dropdown with the chosen value's description under it. Host settings and each player's own
///         choices both use it. The dropdown is refilled only when the option's choices change, so a state the server sends
///         for an unrelated reason does not close a list the player has open.
/// </summary>
public sealed class KsMinigameOptionPicker : BoxContainer
{
    /// <summary>On the dropdown, so Baron can keep its text clear of the arrow.</summary>
    public const string StyleClassPickerButton = "KsMinigamePickerButton";

    private readonly OptionButton _button = new();
    private readonly RichTextLabel? _description;

    // Index in the dropdown to the value it stands for; null is "random".
    private List<string?> _values = [];
    private string _signature = string.Empty;

    /// <summary>The player picked a value; null means random.</summary>
    public event Action<string?>? Picked;

    /// <param name="showDescription">Whether the chosen choice's description sits under the dropdown.</param>
    /// <param name="expand">Whether the picker takes the room it is given, or stays as wide as its content.</param>
    /// <param name="descriptionWidth">Where the description wraps; null for as wide as the picker is given.</param>
    public KsMinigameOptionPicker(bool showDescription, float? descriptionWidth = null, bool expand = true)
    {
        Orientation = LayoutOrientation.Vertical;
        // Inside a table the picker keeps its own width: an expanding cell shares the row's spare room with the player
        // column and takes it all for a frame whenever the rows are rebuilt.
        HorizontalExpand = expand;
        _button.HorizontalExpand = expand;
        _button.AddStyleClass(StyleClassPickerButton);
        AddChild(_button);

        if (showDescription)
        {
            _description = new RichTextLabel { Visible = false, HorizontalExpand = expand };
            if (descriptionWidth is { } width)
                _description.MaxWidth = width;
            AddChild(_description);
        }

        _button.OnItemSelected += OnItemSelected;
    }

    public void Update(KsMinigameOption option, string? value, bool enabled)
    {
        Refill(option);
        _button.Disabled = !enabled;
        _button.SelectId(Math.Max(0, _values.IndexOf(value)));

        if (_description == null)
            return;

        var text = Describe(option, value);
        _description.Visible = text != null;
        if (text != null)
            _description.SetMessage(FormattedMessage.FromUnformatted(text), defaultColor: KsTguiPalettes.Label);
    }

    /// <summary>The text a chosen value is shown as, "random" for none.</summary>
    public static string ChoiceName(KsMinigameOption option, string? value)
    {
        var choice = option.Choices.FirstOrDefault(candidate => candidate.Value == value);
        return Loc.GetString(choice?.Name ?? "ks-minigames-random", ("value", choice?.Value ?? value ?? string.Empty));
    }

    /// <summary>What a chosen value's description says, or null if it has none.</summary>
    public static string? Describe(KsMinigameOption option, string? value)
    {
        var choice = option.Choices.FirstOrDefault(candidate => candidate.Value == value);
        return choice?.Description is { } description ? Loc.GetString(description) : null;
    }

    private void Refill(KsMinigameOption option)
    {
        var signature = string.Join('|', option.Choices.Select(choice => $"{choice.Value}={choice.Name}"))
                        + (option.AllowRandom ? "|random" : string.Empty);
        if (signature == _signature)
            return;

        _signature = signature;
        _values = [];
        _button.Clear();

        if (option.AllowRandom)
            AddValue(null, Loc.GetString("ks-minigames-random"));

        foreach (var choice in option.Choices)
        {
            AddValue(choice.Value, Loc.GetString(choice.Name, ("value", choice.Value)));
        }
    }

    private void AddValue(string? value, string text)
    {
        _button.AddItem(text, _values.Count);
        _values.Add(value);
    }

    private void OnItemSelected(OptionButton.ItemSelectedEventArgs args)
    {
        _button.SelectId(args.Id);
        Picked?.Invoke(_values[args.Id]);
    }
}
