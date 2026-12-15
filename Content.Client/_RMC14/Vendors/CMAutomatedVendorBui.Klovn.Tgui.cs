using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Vendor;
using Content.Shared._KS14.Vendors;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Localizations;
using Robust.Shared.Localization;

namespace Content.Client._RMC14.Vendors;

// The tgui layout of every automated vendor, picked when the window opens. What may be taken, and what a section still
//      asks, come from the rule both windows share (SharedCMAutomatedVendorSystem.Klovn.VendBlock.cs); this maps it to text.
public sealed partial class CMAutomatedVendorBui
{
    [Dependency] private ContentLocalizationManager _ksContentLocalizationManager = default!;
    [Dependency] private ILocalizationManager _ksLocalizationManager = default!;

    [ViewVariables]
    private KsTguiCMVendorWindow? _ksTguiWindow;

    /// <summary>
    ///     A section or entry name from YAML: a locale id where it is one, else the text as written. Owner ruling: this
    ///         is the intended rule, not a defect to unify; vendor YAML mixes both and either is correct.
    /// </summary>
    private string KsResolveName(string name)
    {
        return _ksLocalizationManager.TryGetString(name, out var localized) ? localized : name;
    }

    /// <summary>
    ///     Opens the tgui window instead of the stock one.
    /// </summary>
    private bool KsOpenTguiWindow()
    {
        if (!KsTguiTheme.UsePortedWindows())
            return false;

        _ksTguiWindow = this.CreateWindow<KsTguiCMVendorWindow>();
        if (EntMan.TryGetComponent(Owner, out MetaDataComponent? metaDataComponent))
            _ksTguiWindow.Title = _ksContentLocalizationManager.GetLocalizedEntityName(Owner, EntMan, metaDataComponent.EntityName);

        _ksTguiWindow.OnVend += KsOnTguiVend;

        if (EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? vendorComponent))
        {
            foreach (var section in vendorComponent.Sections)
            {
                var uiSection = _ksTguiWindow.AddSection(KsResolveName(section.Name));
                var emphasis = section.TakeAll != null || section.TakeOne != null
                    ? KsTguiCMVendorEntryEmphasis.Mandatory
                    : KsTguiCMVendorEntryEmphasis.None;

                foreach (var entry in section.Entries)
                {
                    if (!_prototype.TryIndex(entry.Id, out var entityPrototype))
                    {
                        uiSection.AddEntry(null);
                        continue;
                    }

                    var name = entry.Name is { } entryName
                        ? KsResolveName(entryName).Replace("\\n", " ")
                        : _ksContentLocalizationManager.GetLocalizedPrototypeName(entityPrototype);
                    var entryEmphasis = emphasis == KsTguiCMVendorEntryEmphasis.None && entry.Recommended
                        ? KsTguiCMVendorEntryEmphasis.Recommended
                        : emphasis;

                    uiSection.AddEntry(new KsTguiCMVendorEntry(
                        entry.Id,
                        name,
                        _ksContentLocalizationManager.GetLocalizedPrototypeDescription(entityPrototype),
                        entryEmphasis));
                }
            }
        }

        KsRefreshTguiWindow();
        return true;
    }

    private void KsOnTguiVend(int sectionIndex, int entryIndex)
    {
        if (!EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? vendorComponent) ||
            sectionIndex >= vendorComponent.Sections.Count ||
            entryIndex >= vendorComponent.Sections[sectionIndex].Entries.Count)
        {
            return;
        }

        // As the stock window: the indexes of every entry of the section that the pressed one links to.
        var section = vendorComponent.Sections[sectionIndex];
        var linkedEntryIndexes = new List<int>();
        foreach (var linkedEntry in section.Entries[entryIndex].LinkedEntries)
        {
            for (var index = 0; index < section.Entries.Count; index++)
            {
                if (section.Entries[index].Id == linkedEntry)
                    linkedEntryIndexes.Add(index);
            }
        }

        OnButtonPressed(sectionIndex, entryIndex, linkedEntryIndexes);
    }

    /// <summary>
    ///     Refreshes the tgui window, if it is the one open. Returns whether it was.
    /// </summary>
    private bool KsRefreshTguiWindow()
    {
        if (_ksTguiWindow == null)
            return false;

        if (!EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? vendorComponent))
            return true;

        var vendorSystem = EntMan.System<SharedCMAutomatedVendorSystem>();
        LocId? currency = null;
        if (EntMan.TryGetComponent(Owner, out KsVendorCurrencyComponent? currencyComponent))
            currency = currencyComponent.Name;
        var anyEntryWithPoints = false;
        var vendorUserComponent = EntMan.GetComponentOrNull<CMVendorUserComponent>(_player.LocalEntity);
        var userPoints = vendorSystem.KsGetUserPoints(vendorComponent, vendorUserComponent);

        var sectionCount = Math.Min(vendorComponent.Sections.Count, _ksTguiWindow.Sections.Count);
        for (var sectionIndex = 0; sectionIndex < sectionCount; sectionIndex++)
        {
            var section = vendorComponent.Sections[sectionIndex];
            var uiSection = _ksTguiWindow.Sections[sectionIndex];
            KsRefreshTguiSectionStatus(vendorSystem, vendorComponent, uiSection, vendorUserComponent, section);

            var entryCount = Math.Min(section.Entries.Count, uiSection.Entries.Count);
            for (var entryIndex = 0; entryIndex < entryCount; entryIndex++)
            {
                var entry = section.Entries[entryIndex];
                if (entry.Points != null)
                    anyEntryWithPoints = true;

                if (uiSection.Entries[entryIndex] is not { } uiEntry)
                    continue;

                var reason = KsBlockReasonText(
                    vendorSystem.KsGetEntryBlockReason(vendorComponent, section, entry, _player.LocalEntity),
                    entry,
                    currency);

                string? priceText = null;
                var priceColor = KsTguiPalettes.TextDim;
                if (entry.Points is { } points)
                {
                    priceText = points == 0
                        ? Loc.GetString("ks-tgui-cm-vendor-free")
                        : currency is { } currencyName
                            ? Loc.GetString("ks-tgui-cm-vendor-price-currency", ("amount", points), ("currency", Loc.GetString(currencyName, ("amount", points))))
                            : Loc.GetString("ks-tgui-cm-vendor-price", ("points", points));
                    priceColor = vendorUserComponent == null || userPoints < points
                        ? KsTguiPalettes.Bad
                        : KsTguiColors.Shade(KsTguiColor.Gold, 0f);
                }
                else if (entry.Amount is { } amount)
                {
                    priceText = Loc.GetString("ks-tgui-vending-stock-left", ("amount", amount));
                    priceColor = amount > 0 ? KsTguiPalettes.TextDim : KsTguiPalettes.Bad;
                }

                uiEntry.SetState(priceText, priceColor, reason);
            }
        }

        _ksTguiWindow.SetPoints(anyEntryWithPoints ? userPoints : null, currency: currency);
        return true;
    }

    /// <summary>
    ///     Why the entry can't be taken, as the row says it; null when it can.
    /// </summary>
    private string? KsBlockReasonText(KsVendorEntryBlockReason reason, CMVendorEntry entry, LocId? currency)
    {
        return reason switch
        {
            KsVendorEntryBlockReason.None => null,
            KsVendorEntryBlockReason.MissingPerk => KsRequiredPerkReason(entry),
            KsVendorEntryBlockReason.ChoicesUsedUp => Loc.GetString("ks-tgui-cm-vendor-reason-choices"),
            KsVendorEntryBlockReason.OutOfStock => Loc.GetString("ks-tgui-cm-vendor-reason-out-of-stock"),
            KsVendorEntryBlockReason.Taken => Loc.GetString("ks-tgui-cm-vendor-reason-taken"),
            KsVendorEntryBlockReason.CannotAfford => Loc.GetString(currency == null ? "ks-tgui-cm-vendor-reason-points" : "ks-tgui-cm-vendor-reason-cannot-afford"),
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
        };
    }

    private string KsRequiredPerkReason(CMVendorEntry entry)
    {
        var perkName = entry.KsRequiredPerk is { } perkId && _prototype.TryIndex(perkId, out var perkPrototype)
            ? Loc.GetString(perkPrototype.Name)
            : entry.KsRequiredPerk?.Id ?? string.Empty;
        return Loc.GetString("ks-tgui-cm-vendor-reason-perk", ("perk", perkName));
    }

    /// <summary>
    ///     What the section still asks of the player, after its title.
    /// </summary>
    private void KsRefreshTguiSectionStatus(
        SharedCMAutomatedVendorSystem vendorSystem,
        CMAutomatedVendorComponent vendorComponent,
        KsTguiCMVendorSection uiSection,
        CMVendorUserComponent? vendorUserComponent,
        CMVendorSection section)
    {
        var (status, color) = vendorSystem.KsGetSectionStatus(section, vendorUserComponent, out var choicesLeft) switch
        {
            KsVendorSectionStatus.TakeAll => (Loc.GetString("ks-tgui-cm-vendor-take-all"), KsTguiPalettes.Average),
            KsVendorSectionStatus.TakeOne => (Loc.GetString("ks-tgui-cm-vendor-take-one"), KsTguiPalettes.Average),
            KsVendorSectionStatus.Choose => (Loc.GetString("ks-tgui-cm-vendor-choose", ("amount", choicesLeft)), KsTguiPalettes.Label),
            _ => ((string?) null, KsTguiPalettes.Label),
        };

        var alsoVendPending = vendorSystem.KsAlsoVendPending(vendorComponent, section, vendorUserComponent);
        uiSection.SetStatus(status, color, alsoVendPending);
    }
}
