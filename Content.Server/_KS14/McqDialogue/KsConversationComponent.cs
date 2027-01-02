using Content.Shared._KS14.McqDialogue;

namespace Content.Server._KS14.McqDialogue;

/// <summary>
///     Something that can be talked to: activating it asks the user a fixed run of questions, one dialogue each. Every
///         option moves on, so there are no wrong answers, and answering the last one raises
///         <see cref="KsConversationFinishedEvent"/>. Closing a dialogue, walking off or leaving the body first loses
///         the progress, and the next talk starts at the first question again.
/// </summary>
[RegisterComponent, Access(typeof(KsConversationSystem))]
public sealed partial class KsConversationComponent : Component
{
    /// <summary>
    ///     How the dialogues look and what they need to stay open. Their prompt comes from <see cref="Steps"/>.
    /// </summary>
    [DataField]
    public McqDialogueSettings Settings = new();

    /// <summary>
    ///     The questions, in the order they are asked.
    /// </summary>
    [DataField(required: true)]
    public List<KsConversationStep> Steps = [];

    /// <summary>
    ///     Where each user now talking to this has got to.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, KsConversationProgress> Progress = [];
}

[DataDefinition]
public sealed partial class KsConversationStep
{
    [DataField(required: true)]
    public LocId Prompt;

    [DataField(required: true)]
    public List<KsConversationOption> Options = [];
}

[DataDefinition]
public sealed partial class KsConversationOption
{
    [DataField(required: true)]
    public LocId Text;

    /// <summary>
    ///     If set, asked in place of the next step's prompt, so that what was said can be answered. Unused on the last
    ///         step, which nothing follows.
    /// </summary>
    [DataField]
    public LocId? Reply;
}

/// <param name="Step">Index into <see cref="KsConversationComponent.Steps"/>.</param>
/// <param name="DialogueUid">The dialogue now asking that step.</param>
public readonly record struct KsConversationProgress(int Step, EntityUid DialogueUid);

/// <summary>
///     Raised on a <see cref="KsConversationComponent"/> entity once <paramref name="User"/> has answered its last
///         question.
/// </summary>
[ByRefEvent]
public readonly record struct KsConversationFinishedEvent(EntityUid User);
