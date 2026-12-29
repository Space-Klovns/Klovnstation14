using Content.Client._KS14.Tgui.Controls;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Windows.Cargo;

/// <summary>
///     The cargo console's funds page: withdrawing from the console's account or moving money to another, up to the transfer
///         limit, and lifting that limit.
/// </summary>
public sealed class KsTguiCargoFundsPage : BoxContainer
{
    private readonly IPrototypeManager _prototypeManager;

    private readonly Label _transferLimitLabel = new();
    private readonly Label _unlimitedLabel = new()
    {
        Text = Loc.GetString("ks-tgui-cargo-unlimited"),
        FontColorOverride = KsTguiCargoColors.Gold,
        Visible = false,
        Margin = new Thickness(8f, 0f, 0f, 0f),
    };
    private readonly OptionButton _actionOptions = new() { HorizontalExpand = true };
    private readonly KsTguiNumberInput _amountInput = new() { Format = "0", WidthPixels = 75f, MinValue = 0f };
    private readonly KsTguiButton _accountActionButton = new()
    {
        Text = Loc.GetString("cargo-console-menu-account-action-button"),
        Icon = KsTguiIcons.Check,
        Color = KsTguiColor.Green,
        Fluid = true,
        Margin = new Thickness(0f, 6f, 0f, 0f),
    };

    /// <summary>
    ///     The account to send to, null to withdraw, and how much.
    /// </summary>
    public event Action<ProtoId<CargoAccountPrototype>?, int>? OnAccountAction;

    public event Action? OnToggleLimit;

    public KsTguiCargoFundsPage(IPrototypeManager prototypeManager)
    {
        _prototypeManager = prototypeManager;
        Orientation = LayoutOrientation.Vertical;
        VerticalExpand = true;

        var list = new KsTguiLabeledList();
        var limitItem = list.AddItem(Loc.GetString("ks-tgui-cargo-transfer-limit"));
        limitItem.AddChild(_transferLimitLabel);
        limitItem.AddChild(_unlimitedLabel);

        _actionOptions.OnItemSelected += args => _actionOptions.SelectId(args.Id);
        list.AddItem(Loc.GetString("ks-tgui-cargo-account-action")).AddChild(_actionOptions);

        _amountInput.SetValue(10f);
        list.AddItem(Loc.GetString("ks-tgui-cargo-amount")).AddChild(_amountInput);

        _accountActionButton.OnPressed += _ => OnAccountAction?.Invoke(SelectedAccount(), (int)_amountInput.Value);

        var limitToggleButton = new KsTguiButton
        {
            Text = Loc.GetString("cargo-console-menu-toggle-account-lock-button"),
            Icon = KsTguiIcons.Lock,
            Fluid = true,
            Margin = new Thickness(0f, 6f, 0f, 0f),
        };
        limitToggleButton.OnPressed += _ => OnToggleLimit?.Invoke();

        var section = new KsTguiSection { Fill = true, Scrollable = true };
        section.AddChild(list);
        section.AddChild(_accountActionButton);
        section.AddChild(limitToggleButton);
        AddChild(section);
    }

    /// <summary>
    ///     The account picked in the action list; null for a withdrawal, which has none.
    /// </summary>
    private ProtoId<CargoAccountPrototype>? SelectedAccount()
    {
        if (_actionOptions.ItemCount == 0)
            return null;

        return (ProtoId<CargoAccountPrototype>?)_actionOptions.SelectedMetadata;
    }

    /// <summary>
    ///     Lists the withdrawal and the bank's accounts, the console's own aside.
    /// </summary>
    public void PopulateActions(StationBankAccountComponent bank, CargoOrderConsoleComponent console)
    {
        var selectedAccount = SelectedAccount();
        var selectedId = _actionOptions.SelectedId;

        var i = 0;
        _actionOptions.Clear();
        _actionOptions.AddItem(Loc.GetString("cargo-console-menu-account-action-option-withdraw"), i);
        _actionOptions.SetItemMetadata(i, null!);
        i++;
        foreach (var account in bank.Accounts.Keys)
        {
            if (account == console.Account)
                continue;

            var accountProto = _prototypeManager.Index(account);
            _actionOptions.AddItem(Loc.GetString("cargo-console-menu-account-action-option-transfer", ("code", Loc.GetString(accountProto.Code))), i);
            _actionOptions.SetItemMetadata(i, account);
            i++;
        }

        // Keep the player's choice across the state updates that rebuild the list.
        if (selectedId > 0 && selectedId < i && Equals(_actionOptions.GetItemMetadata(selectedId), (object?)selectedAccount))
            _actionOptions.SelectId(selectedId);
        else
            _actionOptions.SelectId(0);
    }

    /// <summary>
    ///     Follows the balance and the console's limit and cooldown, which change with no new state.
    /// </summary>
    /// <param name="balance">What the console's account holds.</param>
    public void Refresh(int balance, CargoOrderConsoleComponent console, TimeSpan now)
    {
        _transferLimitLabel.Text = Loc.GetString("ks-tgui-cargo-transfer-limit-value", ("limit", (int)(balance * console.TransferLimit)));
        _unlimitedLabel.Visible = console.TransferUnbounded;
        _amountInput.MaxValue = (int)(console.TransferLimit * balance);
        _accountActionButton.Disabled = _amountInput.Value <= 0 ||
                                        _amountInput.Value > balance * console.TransferLimit ||
                                        now < console.NextAccountActionTime;
    }
}
