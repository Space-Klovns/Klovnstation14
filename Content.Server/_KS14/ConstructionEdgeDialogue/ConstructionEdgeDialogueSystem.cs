using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Construction.Conditions;
using Content.Server.Construction;
using Content.Server.Construction.Components;
using Content.Shared._KS14.Construction;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Construction;
using Content.Shared.Construction.Steps;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._KS14.ConstructionEdgeDialogue;

/// <summary>
///     A radial menu, on alt-click, of the construction edges that can be taken from the current node, as which part to
///         amputate in surgery: picking one makes the next tool use go down it. Other systems can add options of their
///         own (<see cref="KsConstructionEdgeMenuGetExtraOptionsEvent"/>), as attaching what the user holds or tending
///         wounds. Options can sit under groups, as body parts (<see cref="ConstructionEdgeDialogueComponent.Groups"/>).
///         The menu opens again for whoever opened it once what they picked is done, so the next can be picked.
/// </summary>
public sealed partial class ConstructionEdgeDialogueSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private BodyHierarchySystem _bodyHierarchySystem = default!;
    [Dependency] private ConstructionSystem _constructionSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private UserInterfaceSystem _userInterfaceSystem = default!;

    [Dependency] private EntityQuery<ConstructionComponent> _constructionQuery = default!;

    private const string BoundUserInterface = "KsConstructionEdgeMenuBoundUserInterface";

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<ConstructionEdgeDialogueComponent> entity, ref MapInitEvent args)
    {
        if (!_userInterfaceSystem.HasUi(entity, KsConstructionEdgeMenuUiKey.Key))
            _userInterfaceSystem.SetUi(entity.Owner, KsConstructionEdgeMenuUiKey.Key, new InterfaceData(BoundUserInterface));
    }

    [SubscribeLocalEvent]
    private void OnGetAltVerb(Entity<ConstructionEdgeDialogueComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanComplexInteract ||
            !args.CanInteract ||
            !HasOptions(entity, args.User))
        {
            return;
        }

        var userUid = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Priority = 10, // the alt-click itself
            Act = () => OpenFromVerb(entity, userUid),
            Text = Loc.GetString(entity.Comp.Loc),
            // The right-click menu shows the examine verb below instead.
            KsHiddenInMenu = true,
        });
    }

    [SubscribeLocalEvent]
    private void OnGetExamineVerb(Entity<ConstructionEdgeDialogueComponent> entity, ref GetVerbsEvent<ExamineVerb> args)
    {
        if (!args.CanAccess ||
            !args.CanComplexInteract ||
            !args.CanInteract ||
            !HasOptions(entity, args.User))
        {
            return;
        }

        var userUid = args.User;
        args.Verbs.Add(new ExamineVerb
        {
            // Below Examine's 10, and with no category, so it is the entry straight after Examine in the menu.
            Priority = 9,
            Act = () => OpenFromVerb(entity, userUid),
            Text = Loc.GetString(entity.Comp.Loc),
            ShowOnExamineTooltip = false,
            CloseMenu = true,
        });
    }

    private void OpenFromVerb(Entity<ConstructionEdgeDialogueComponent> entity, EntityUid userUid)
    {
        entity.Comp.LastGroup = null;
        Open(entity, userUid, GetOptions(entity, userUid));
    }

    /// <param name="openGroup">The group to open the menu at, if it still has anything to pick.</param>
    private void Open(Entity<ConstructionEdgeDialogueComponent> entity,
        EntityUid userUid,
        (List<KsConstructionEdgeMenuOption> Options, List<KsConstructionEdgeMenuGroup> Groups) menu,
        string? openGroup = null)
    {
        entity.Comp.User = userUid;
        _userInterfaceSystem.OpenUi(entity.Owner, KsConstructionEdgeMenuUiKey.Key, userUid);
        var (options, groups) = menu;
        if (openGroup != null && !options.Exists(option => option.Group == openGroup))
            openGroup = null;

        _userInterfaceSystem.SetUiState(entity.Owner, KsConstructionEdgeMenuUiKey.Key, new KsConstructionEdgeMenuState(options, groups, openGroup));
    }

    /// <summary>
    ///     Opens the menu again for whoever last opened it, once what they picked is done, all its steps, if they can
    ///         still reach it and there is anything to pick: at the group of what they picked, as the same body part.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStepCompleted(Entity<ConstructionEdgeDialogueComponent> entity, ref KsConstructionStepCompletedEvent args)
    {
        if (!args.EdgeCompleted ||
            entity.Comp.User is not { } userUid ||
            args.User != userUid ||
            TerminatingOrDeleted(userUid) ||
            !_interactionSystem.InRangeUnobstructed(userUid, entity.Owner))
        {
            return;
        }

        var menu = GetOptions(entity, userUid);
        if (menu.Options.Count > 0)
            Open(entity, userUid, menu, entity.Comp.LastGroup);
    }

    /// <summary>
    ///     Something else picked from the menu, as tending a wound, replaces an edge that was picked but not yet begun,
    ///         so examining shows only what was picked last.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnExtraSelected(Entity<ConstructionEdgeDialogueComponent> entity, ref KsConstructionEdgeMenuExtraSelectedEvent args)
    {
        if (_constructionQuery.TryComp(entity, out var constructionComponent) &&
            constructionComponent.StepIndex == 0)
        {
            ConstructionSystem.SetEdgeIndex(constructionComponent, null);
        }
    }

    /// <summary>
    ///     Makes the next tool use go down the edge picked, if it can still be taken.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEdgePicked(Entity<ConstructionEdgeDialogueComponent> entity, ref KsConstructionEdgeMenuEdgePickedEvent args)
    {
        if (!int.TryParse(args.Id.AsSpan(KsConstructionEdgeMenuSystem.EdgePrefix.Length), out var index) ||
            !TryGetMenuNode(entity, out var constructionComponent, out var currentNode) ||
            index < 0 ||
            index >= currentNode.Edges.Count)
        {
            return;
        }

        var edge = currentNode.Edges[index];
        if (!IsOffered(entity, edge))
            return;

        // Shown, but can't be done yet, as with gloves on the hand: say why.
        foreach (var condition in edge.Conditions)
        {
            if (condition is IKsMenuBlockingCondition blockingCondition &&
                blockingCondition.TryGetBlockedPopup(entity.Owner, EntityManager, out var popup))
            {
                _popupSystem.PopupEntity(popup, entity.Owner, args.User);
                return;
            }
        }

        ConstructionSystem.KsSelectEdge(constructionComponent, index);
        entity.Comp.LastGroup = entity.Comp.NodeGroups.GetValueOrDefault(edge.Target);
    }

    /// <summary>
    ///     What <paramref name="userUid"/> can pick now: the current node's edges whose conditions hold, then the extras,
    ///         and the groups they are under.
    /// </summary>
    private (List<KsConstructionEdgeMenuOption> Options, List<KsConstructionEdgeMenuGroup> Groups) GetOptions(Entity<ConstructionEdgeDialogueComponent> entity, EntityUid userUid)
    {
        var options = new List<KsConstructionEdgeMenuOption>();
        var groups = new List<KsConstructionEdgeMenuGroup>();

        if (TryGetMenuNode(entity, out var constructionComponent, out var currentNode))
        {
            for (var index = 0; index < currentNode.Edges.Count; index++)
            {
                var edge = currentNode.Edges[index];
                if (!IsOffered(entity, edge))
                    continue;

                var inProgress = constructionComponent.EdgeIndex == index;
                var stepIndex = inProgress ? constructionComponent.StepIndex : 0;
                var icon = entity.Comp.NodeIcons.GetValueOrDefault(edge.Target);
                var organUid = icon == null ? GetOrgan(entity, edge) : null;

                options.Add(new KsConstructionEdgeMenuOption(
                    KsConstructionEdgeMenuSystem.EdgePrefix + index,
                    entity.Comp.LabelPrefix + edge.Target.Replace(' ', '-'),
                    Icon: icon ?? (organUid == null ? GetStepIcon(edge, stepIndex) : null),
                    IconEntity: GetNetEntity(organUid),
                    Group: entity.Comp.NodeGroups.GetValueOrDefault(edge.Target),
                    InProgress: inProgress));
            }
        }

        var ev = new KsConstructionEdgeMenuGetExtraOptionsEvent(userUid, options, groups);
        RaiseLocalEvent(entity, ref ev);

        foreach (var group in entity.Comp.Groups)
        {
            if (!groups.Exists(existing => existing.Id == group.Id))
                groups.Add(new KsConstructionEdgeMenuGroup(group.Id, group.Label, group.Icon));
        }

        return (options, groups);
    }

    /// <summary>
    ///     Whether there is anything for <paramref name="userUid"/> to pick, without building the menu: an edge, or
    ///         else an extra.
    /// </summary>
    private bool HasOptions(Entity<ConstructionEdgeDialogueComponent> entity, EntityUid userUid)
    {
        if (TryGetMenuNode(entity, out _, out var currentNode))
        {
            foreach (var edge in currentNode.Edges)
            {
                if (IsOffered(entity, edge))
                    return true;
            }
        }

        var ev = new KsConstructionEdgeMenuGetExtraOptionsEvent(userUid, new List<KsConstructionEdgeMenuOption>(), new List<KsConstructionEdgeMenuGroup>());
        RaiseLocalEvent(entity, ref ev);
        return ev.Options.Count > 0;
    }

    /// <summary>
    ///     The current node, if it is one whose edges the menu offers.
    /// </summary>
    private bool TryGetMenuNode(Entity<ConstructionEdgeDialogueComponent> entity,
        [NotNullWhen(true)] out ConstructionComponent? constructionComponent,
        [NotNullWhen(true)] out ConstructionGraphNode? currentNode)
    {
        currentNode = null;
        if (!_constructionQuery.TryComp(entity, out constructionComponent) ||
            !entity.Comp.NodeNames.Contains(constructionComponent.Node))
        {
            return false;
        }

        currentNode = _constructionSystem.GetCurrentNode(entity.Owner, construction: constructionComponent);
        return currentNode != null;
    }

    private bool IsOffered(Entity<ConstructionEdgeDialogueComponent> entity, ConstructionGraphEdge edge)
    {
        return !entity.Comp.BlacklistedTargets.Contains(edge.Target) && CheckMenuConditions(entity.Owner, edge);
    }

    /// <summary>
    ///     Whether <paramref name="edge"/> shows in the menu: its conditions hold, except those that say why when it is
    ///         picked instead (<see cref="IKsMenuBlockingCondition"/>).
    /// </summary>
    private bool CheckMenuConditions(EntityUid uid, ConstructionGraphEdge edge)
    {
        foreach (var condition in edge.Conditions)
        {
            if (condition is not IKsMenuBlockingCondition && !condition.Condition(uid, EntityManager))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     The organ an edge works on, shown for it if its target node has no icon: the one its <see cref="HasOrgan"/>
    ///         condition asks for, as the eyes for removing them.
    /// </summary>
    private EntityUid? GetOrgan(EntityUid uid, ConstructionGraphEdge edge)
    {
        foreach (var condition in edge.Conditions)
        {
            if (condition is HasOrgan { Inverted: false } hasOrgan &&
                _bodyHierarchySystem.TryGetOrgan(uid, hasOrgan.Category, out var organ))
            {
                return organ.Value.Owner;
            }
        }

        return null;
    }

    /// <summary>
    ///     What to show for an edge with no icon of its own that works on no organ: the icon of the tool the step at
    ///         <paramref name="stepIndex"/> takes.
    /// </summary>
    private SpriteSpecifier? GetStepIcon(ConstructionGraphEdge edge, int stepIndex)
    {
        if (stepIndex >= edge.Steps.Count ||
            edge.Steps[stepIndex] is not ToolConstructionGraphStep toolStep ||
            !_prototypeManager.TryIndex<ToolQualityPrototype>(toolStep.Tool, out var quality))
        {
            return null;
        }

        return quality.Icon;
    }
}
