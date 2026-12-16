using System.Linq;
using Content.Shared._KS14.Vendors; // KS14
using Content.Shared._RMC14.Vendors;
using Content.Shared.Mind;
using Content.Shared.Roles.Jobs;
using JetBrains.Annotations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using static System.StringComparison;
using static Robust.Client.UserInterface.Controls.LineEdit;

namespace Content.Client._RMC14.Vendors;

[UsedImplicitly]
public sealed partial class CMAutomatedVendorBui : BoundUserInterface
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IResourceCache _resource = default!;

    private readonly SharedJobSystem _job;
    private readonly SharedMindSystem _mind;

    private CMAutomatedVendorWindow? _window;

    public CMAutomatedVendorBui(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        _job = EntMan.System<SharedJobSystem>();
        _mind = EntMan.System<SharedMindSystem>();
    }

    protected override void Open()
    {
        base.Open();
        if (KsOpenTguiWindow()) // KS14: the tgui layout, CMAutomatedVendorBui.Klovn.Tgui.cs
            return;

        _window = this.CreateWindow<CMAutomatedVendorWindow>();
        _window.Title = EntMan.GetComponentOrNull<MetaDataComponent>(Owner)?.EntityName ?? "ColMarTech Vendor";

        var user = EntMan.GetComponentOrNull<CMVendorUserComponent>(_player.LocalEntity);
        if (EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? vendor))
        {
            for (var sectionIndex = 0; sectionIndex < vendor.Sections.Count; sectionIndex++)
            {
                var section = vendor.Sections[sectionIndex];
                var uiSection = new CMAutomatedVendorSection { Section = section };
                uiSection.Label.SetMessage(GetSectionName(user, section));
                for (var entryIndex = 0; entryIndex < section.Entries.Count; entryIndex++)
                {
                    var entry = section.Entries[entryIndex];
                    var uiEntry = new CMAutomatedVendorEntry();

                    if (_prototype.TryIndex(entry.Id, out var entity))
                    {
                        uiEntry.Texture.Textures = SpriteComponent.GetPrototypeTextures(entity, _resource)
                            .Select(o => o.Default)
                            .ToList();
                        if (entity.TryGetComponent<SpriteComponent>("Sprite", out var entitySprites) &&
                            entitySprites.AllLayers.FirstOrDefault() is { } firstLayer) // KS14: prototype sprites have no built layers
                            uiEntry.Texture.Modulate = firstLayer.Color;

                        uiEntry.Panel.Button.Label.Text = entry.Name?.Replace("\\n", "\n") ?? entity.Name;

                        var name = entity.Name;
                        var color = CMAutomatedVendorPanel.DefaultColor;
                        var borderColor = CMAutomatedVendorPanel.DefaultBorderColor;
                        var hoverColor = CMAutomatedVendorPanel.DefaultBorderColor;
                        if (section.TakeAll != null || section.TakeOne != null)
                        {
                            name = $"Mandatory: {name}";
                            color = Color.FromHex("#251A0C");
                            borderColor = Color.FromHex("#805300");
                            hoverColor = Color.FromHex("#805300");
                        }
                        else if (entry.Recommended)
                        {
                            uiEntry.Panel.Button.Label.Text = $"★ {uiEntry.Panel.Button.Label.Text}";
                            name = $"Recommended: {name}";
                            color = Color.FromHex("#102919");
                            borderColor = Color.FromHex("#3A9B52");
                            hoverColor = Color.FromHex("#3A9B52");
                        }

                        uiEntry.Panel.Color = color;
                        uiEntry.Panel.BorderColor = borderColor;
                        uiEntry.Panel.HoveredColor = hoverColor;

                        var msg = new FormattedMessage();
                        msg.AddText(name);
                        msg.PushNewline();

                        if (!string.IsNullOrWhiteSpace(entity.Description))
                            msg.AddText(entity.Description);

                        var tooltip = new Tooltip();
                        tooltip.SetMessage(msg);

                        uiEntry.TooltipLabel.ToolTip = entity.Description;
                        uiEntry.TooltipLabel.TooltipDelay = 0;
                        uiEntry.TooltipLabel.TooltipSupplier = _ => tooltip;

                        var sectionI = sectionIndex;
                        var entryI = entryIndex;
                        var linkedEntryIndexes = new List<int>();

                        foreach (var linkedEntry in entry.LinkedEntries)
                        {
                            var linkedEntryIndex = 0;
                            foreach (var vendorEntry in section.Entries)
                            {
                                if (vendorEntry.Id == linkedEntry)
                                    linkedEntryIndexes.Add(linkedEntryIndex);

                                linkedEntryIndex++;
                            }
                        }

                        uiEntry.Panel.Button.OnPressed += _ => OnButtonPressed(sectionI, entryI, linkedEntryIndexes);
                    }

                    uiSection.Entries.AddChild(uiEntry);
                }

                _window.Sections.AddChild(uiSection);
            }
        }

        _window.Search.OnTextChanged += OnSearchChanged;
        Refresh();
    }

    private void OnButtonPressed(int sectionIndex, int entryIndex, List<int> linkedEntryIndexes)
    {
        var msg = new CMVendorVendBuiMsg(sectionIndex, entryIndex, linkedEntryIndexes);
        SendPredictedMessage(msg);
    }

    private void OnSearchChanged(LineEditEventArgs args)
    {
        if (_window == null)
            return;

        foreach (var sectionControl in _window.Sections.Children)
        {
            if (sectionControl is not CMAutomatedVendorSection section)
                continue;

            foreach (var entriesControl in section.Entries.Children)
            {
                if (entriesControl is not CMAutomatedVendorEntry entry)
                    continue;

                if (string.IsNullOrWhiteSpace(args.Text))
                    entry.Visible = true;
                else
                    entry.Visible = entry.Panel.Button.Label.Text?.Contains(args.Text, OrdinalIgnoreCase) ?? false;
            }
        }
    }

    public void Refresh()
    {
        if (KsRefreshTguiWindow()) // KS14: the tgui layout
            return;

        if (_window == null)
            return;

        if (!EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? vendor))
            return;

        var anyEntryWithPoints = false;
        var user = EntMan.GetComponentOrNull<CMVendorUserComponent>(_player.LocalEntity);
        var userPoints = vendor.PointsType == null
            ? user?.Points ?? 0
            : user?.ExtraPoints?.GetValueOrDefault(vendor.PointsType) ?? 0;
        for (var sectionIndex = 0; sectionIndex < vendor.Sections.Count; sectionIndex++)
        {
            var section = vendor.Sections[sectionIndex];
            var uiSection = (CMAutomatedVendorSection)_window.Sections.GetChild(sectionIndex);
            uiSection.Label.SetMessage(GetSectionName(user, section));

            // KS14: choices used up is part of KsGetEntryBlockReason (SharedCMAutomatedVendorSystem.Klovn.VendBlock.cs)
            /*
            var sectionDisabled = false;
            if (section.Choices is { } choices)
            {
                if (user?.Choices.GetValueOrDefault(choices.Id) >= choices.Amount ||
                    user == null && choices.Amount <= 0)
                {
                    sectionDisabled = true;
                }
            }
            */

            var anyAmount = false;
            for (var entryIndex = 0; entryIndex < section.Entries.Count; entryIndex++)
            {
                var entry = section.Entries[entryIndex];
                var uiEntry = (CMAutomatedVendorEntry)uiSection.Entries.GetChild(entryIndex);
                var disabled = EntMan.System<SharedCMAutomatedVendorSystem>().KsGetEntryBlockReason(vendor, section, entry, _player.LocalEntity) != KsVendorEntryBlockReason.None; // KS14: was sectionDisabled || entry.Amount <= 0 and the take-all, take-one and points checks below, now the shared rule the tgui window also shows
                // KS14: part of KsGetEntryBlockReason
                /*
                if (section.TakeAll is { } takeAllId)
                {
                    var takeAll = user?.TakeAll;
                    if (takeAll != null && takeAll.Contains((takeAllId, entry.Id)))
                        disabled = true;
                }
                if (section.TakeOne is { } takeOneId)
                {
                    var takeOne = user?.TakeOne;
                    if (takeOne != null && takeOne.Contains(takeOneId))
                        disabled = true;
                }
                */

                if (entry.Points != null)
                {
                    anyEntryWithPoints = true;
                    uiEntry.Amount.Text = $"{entry.Points}P";

                    // KS14: part of KsGetEntryBlockReason
                    /*
                    if (user == null || userPoints < entry.Points)
                    {
                        disabled = true;
                    }
                    */
                }
                else
                {
                    uiEntry.Amount.Text = entry.Amount.ToString();
                }

                uiEntry.Amount.Modulate = disabled ? Color.Red : Color.White;
                uiEntry.Panel.Button.Disabled = disabled;

                if (!string.IsNullOrWhiteSpace(uiEntry.Amount.Text))
                    anyAmount = true;
            }

            for (var entryIndex = 0; entryIndex < section.Entries.Count; entryIndex++)
            {
                var uiEntry = (CMAutomatedVendorEntry)uiSection.Entries.GetChild(entryIndex);
                uiEntry.Amount.Visible = anyAmount;
            }
        }

        _window.PointsLabel.Text = anyEntryWithPoints ? Loc.GetString("ks-cm-vendor-points-remaining", ("points", userPoints)) /* KS14: localised, was $"Points Remaining: {userPoints}" */ : string.Empty;
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        switch (message)
        {
            case CMVendorRefreshBuiMsg:
                Refresh();
                break;
        }
    }

    private FormattedMessage GetSectionName(CMVendorUserComponent? user, CMVendorSection section)
    {
        var name = new FormattedMessage();
        name.PushTag(new MarkupNode("bold", new MarkupParameter(KsResolveName(section.Name) /* KS14: locale id or text */.ToUpperInvariant()), null));
        name.AddText(KsResolveName(section.Name) /* KS14: locale id or text */.ToUpperInvariant());

        // KS14: the take-all, take-one and choices status is KsGetSectionStatus, which the tgui window also shows
        /*
        if (section.TakeAll != null)
        {
            var takeAll = user?.TakeAll;
            foreach (var entry in section.Entries)
            {
                if (takeAll == null || !takeAll.Contains((section.TakeAll, entry.Id)))
                {
                    name.AddText(" (TAKE ALL)");
                    break;
                }
            }
        }
        else if (section.TakeOne != null)
        {
            var takeOne = user?.TakeOne;
            if (takeOne == null || !takeOne.Contains(section.TakeOne))
            {
                name.AddText(" (TAKE ONE)");
            }
        }
        else if (section.Choices is { } choices)
        {
            if (user == null)
            {
                name.AddText($" (CHOOSE {choices.Amount})");
            }
            else
            {
                var left = choices.Amount - user.Choices.GetValueOrDefault(choices.Id);
                if (left > 0)
                    name.AddText($" (CHOOSE {left})");
            }
        }
        */
        // KS14 start: the same texts, from the shared rule
        switch (EntMan.System<SharedCMAutomatedVendorSystem>().KsGetSectionStatus(section, user, out var choicesLeft))
        {
            case KsVendorSectionStatus.TakeAll:
                name.AddText(" (TAKE ALL)");
                break;
            case KsVendorSectionStatus.TakeOne:
                name.AddText(" (TAKE ONE)");
                break;
            case KsVendorSectionStatus.Choose:
                name.AddText($" (CHOOSE {choicesLeft})");
                break;
        }
        // KS14 end

        // KS14 start: a pick from this section also brings the base gear, until the player has had it
        if (EntMan.TryGetComponent(Owner, out CMAutomatedVendorComponent? alsoVendVendor) &&
            EntMan.System<SharedCMAutomatedVendorSystem>().KsAlsoVendPending(alsoVendVendor, section, user))
        {
            name.AddText(Loc.GetString("ks-cm-vendor-also-vend"));
        }
        // KS14 end

        name.Pop();
        return name;
    }
}
