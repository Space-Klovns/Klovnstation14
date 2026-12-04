using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Vendor;
using Content.Shared._KS14.Vendors;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Localizations;
using Robust.Shared.Localization;

namespace Content.Client._RMC14.Vendors;

// The tgui layout of every automated vendor, picked when the window opens. What may be taken is worked out here exactly as
//      the stock window's Refresh and GetSectionName do; keep the two in step when either changes.
public sealed partial class CMAutomatedVendorBui
{
    [Dependency] private ContentLocalizationManager _ksContentLocalizationManager = default!;
    [Dependency] private ILocalizationManager _ksLocalizationManager = default!;

    [ViewVariables]
    private KsTguiCMVendorWindow? _ksTguiWindow;

    /// <summary>
    ///     A section or entry name from YAML: a locale id where it is one, else the text as written.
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
        var userPoints = vendorComponent.PointsType == null
            ? vendorUserComponent?.Points ?? 0
            : vendorUserComponent?.ExtraPoints?.GetValueOrDefault(vendorComponent.PointsType) ?? 0;

        var sectionCount = Math.Min(vendorComponent.Sections.Count, _ksTguiWindow.Sections.Count);
        for (var sectionIndex = 0; sectionIndex < sectionCount; sectionIndex++)
        {
            var section = vendorComponent.Sections[sectionIndex];
            var uiSection = _ksTguiWindow.Sections[sectionIndex];
            KsRefreshTguiSectionStatus(vendorComponent, uiSection, vendorUserComponent, section);

            var choicesUsedUp = false;
            if (section.Choices is { } choices)
            {
                if (vendorUserComponent?.Choices.GetValueOrDefault(choices.Id) >= choices.Amount ||
                    vendorUserComponent == null && choices.Amount <= 0)
                {
                    choicesUsedUp = true;
                }
            }

            var entryCount = Math.Min(section.Entries.Count, uiSection.Entries.Count);
            for (var entryIndex = 0; entryIndex < entryCount; entryIndex++)
            {
                var entry = section.Entries[entryIndex];
                if (entry.Points != null)
                    anyEntryWithPoints = true;

                if (uiSection.Entries[entryIndex] is not { } uiEntry)
                    continue;

                // Why it can't be taken, the first that applies; null when it can. Disabled exactly when the stock window is.
                string? reason = null;
                if (!vendorSystem.KsMeetsEntryRequirements(_player.LocalEntity, entry))
                    reason = KsRequiredPerkReason(entry);
                else if (choicesUsedUp)
                    reason = Loc.GetString("ks-tgui-cm-vendor-reason-choices");
                else if (entry.Amount <= 0)
                    reason = Loc.GetString("ks-tgui-cm-vendor-reason-out-of-stock");
                else if (section.TakeAll is { } takeAllId && vendorUserComponent?.TakeAll is { } takeAll && takeAll.Contains((takeAllId, entry.Id)))
                    reason = Loc.GetString("ks-tgui-cm-vendor-reason-taken");
                else if (section.TakeOne is { } takeOneId && vendorUserComponent?.TakeOne is { } takeOne && takeOne.Contains(takeOneId))
                    reason = Loc.GetString("ks-tgui-cm-vendor-reason-taken");
                else if (entry.Points is { } price && (vendorUserComponent == null || userPoints < price))
                    reason = Loc.GetString(currency == null ? "ks-tgui-cm-vendor-reason-points" : "ks-tgui-cm-vendor-reason-cannot-afford");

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

    private string KsRequiredPerkReason(CMVendorEntry entry)
    {
        var perkName = entry.KsRequiredPerk is { } perkId && _prototype.TryIndex(perkId, out var perkPrototype)
            ? Loc.GetString(perkPrototype.Name)
            : entry.KsRequiredPerk?.Id ?? string.Empty;
        return Loc.GetString("ks-tgui-cm-vendor-reason-perk", ("perk", perkName));
    }

    /// <summary>
    ///     What the section still asks of the player, as the stock window's <c>GetSectionName</c> appends it to the title.
    /// </summary>
    private void KsRefreshTguiSectionStatus(
        CMAutomatedVendorComponent vendorComponent,
        KsTguiCMVendorSection uiSection,
        CMVendorUserComponent? vendorUserComponent,
        CMVendorSection section)
    {
        string? status = null;
        var color = KsTguiPalettes.Label;
        if (section.TakeAll != null)
        {
            var takeAll = vendorUserComponent?.TakeAll;
            foreach (var entry in section.Entries)
            {
                if (takeAll == null || !takeAll.Contains((section.TakeAll, entry.Id)))
                {
                    status = Loc.GetString("ks-tgui-cm-vendor-take-all");
                    color = KsTguiPalettes.Average;
                    break;
                }
            }
        }
        else if (section.TakeOne != null)
        {
            var takeOne = vendorUserComponent?.TakeOne;
            if (takeOne == null || !takeOne.Contains(section.TakeOne))
            {
                status = Loc.GetString("ks-tgui-cm-vendor-take-one");
                color = KsTguiPalettes.Average;
            }
        }
        else if (section.Choices is { } choices)
        {
            var left = vendorUserComponent == null ? choices.Amount : choices.Amount - vendorUserComponent.Choices.GetValueOrDefault(choices.Id);
            if (vendorUserComponent == null || left > 0)
                status = Loc.GetString("ks-tgui-cm-vendor-choose", ("amount", left));
        }

        var alsoVendPending = EntMan.System<SharedCMAutomatedVendorSystem>().KsAlsoVendPending(vendorComponent, section, vendorUserComponent);
        uiSection.SetStatus(status, color, alsoVendPending);
    }
}
