using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.ConstructionEdgeDialogue;

/// <summary>
///     The radial menu of what can be done to something under construction next, as which part to amputate in
///         surgery. Opened by alt-clicking it, and again after each step.
/// </summary>
[Serializable, NetSerializable]
public enum KsConstructionEdgeMenuUiKey : byte
{
    Key,
}

/// <param name="Id">Sent back when it is picked.</param>
/// <param name="Label">What it is called. Takes the arguments <c>item</c>, the name of <paramref name="Item"/>, and
///     <c>part</c>, <paramref name="Part"/> localised.</param>
/// <param name="Icon">What to show for it. If null, <paramref name="IconPrototype"/> is shown, else
///     <paramref name="IconEntity"/>, else <paramref name="Item"/>.</param>
/// <param name="IconPrototype">An entity prototype to show for it, as a tool that does it.</param>
/// <param name="IconEntity">An entity to show for it, as the organ it is about.</param>
/// <param name="Item">An entity it is about, as what is being attached.</param>
/// <param name="Group">The <see cref="KsConstructionEdgeMenuGroup"/> it is under, or null for the top of the menu.</param>
/// <param name="InProgress">Whether it is the edge already under way, which carries on from its next step.</param>
[Serializable, NetSerializable]
public sealed record KsConstructionEdgeMenuOption(
    string Id,
    LocId Label,
    SpriteSpecifier? Icon = null,
    EntProtoId? IconPrototype = null,
    NetEntity? IconEntity = null,
    NetEntity? Item = null,
    LocId? Part = null,
    string? Group = null,
    bool InProgress = false);

/// <summary>
///     A button opening a ring of the options under it, as a body part with what can be done to it.
/// </summary>
[Serializable, NetSerializable]
public sealed record KsConstructionEdgeMenuGroup(string Id, LocId Label, SpriteSpecifier Icon);

/// <param name="OpenGroup">The group to open the menu at, as the body part just worked on, or null for its top.</param>
[Serializable, NetSerializable]
public sealed class KsConstructionEdgeMenuState(
    List<KsConstructionEdgeMenuOption> options,
    List<KsConstructionEdgeMenuGroup> groups,
    string? openGroup = null) : BoundUserInterfaceState
{
    public readonly List<KsConstructionEdgeMenuOption> Options = options;
    public readonly List<KsConstructionEdgeMenuGroup> Groups = groups;
    public readonly string? OpenGroup = openGroup;
}

[Serializable, NetSerializable]
public sealed class KsConstructionEdgeMenuSelectMessage(string id) : BoundUserInterfaceMessage
{
    public readonly string Id = id;
}

/// <summary>
///     Raised on the server on something with a construction edge menu, for options that aren't its edges, as attaching
///         what the user holds. They can go under the menu's own groups, which are added after.
/// </summary>
[ByRefEvent]
public record struct KsConstructionEdgeMenuGetExtraOptionsEvent(
    EntityUid User,
    List<KsConstructionEdgeMenuOption> Options,
    List<KsConstructionEdgeMenuGroup> Groups);

/// <summary>
///     Raised on something with a construction edge menu when the user picks an option that isn't one of its edges, on
///         the server and, predicting it, the picking client.
/// </summary>
[ByRefEvent]
public record struct KsConstructionEdgeMenuExtraSelectedEvent(EntityUid User, string Id);

/// <summary>
///     Raised on the server on something with a construction edge menu when the user picks one of its edges, by its
///         option id.
/// </summary>
[ByRefEvent]
public record struct KsConstructionEdgeMenuEdgePickedEvent(EntityUid User, string Id);
