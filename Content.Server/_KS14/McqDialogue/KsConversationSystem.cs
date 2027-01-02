using System.Globalization;
using Content.Shared._KS14.McqDialogue;
using Content.Shared.Interaction;
using Robust.Shared.Player;

namespace Content.Server._KS14.McqDialogue;

/// <summary>
///     Runs <see cref="KsConversationComponent"/>: asks its questions one dialogue at a time and remembers how far each
///         user has got.
/// </summary>
public sealed partial class KsConversationSystem : EntitySystem
{
    [Dependency] private McqDialogueSystem _mcqDialogueSystem = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;

    [SubscribeLocalEvent]
    private void OnActivateInWorld(Entity<KsConversationComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled ||
            !args.Complex ||
            entity.Comp.Steps.Count == 0 ||
            !_actorQuery.HasComp(args.User))
            return;

        // Does nothing while the user's dialogue about this is still open
        args.Handled = TryAsk(entity, args.User, step: 0, reply: null);
    }

    [SubscribeLocalEvent]
    private void OnSelected(Entity<KsConversationComponent> entity, ref McqDialogueSelectedEvent args)
    {
        if (!IsCurrent(entity, args.Actor, args.Dialogue, out var progress))
            return;

        // The dialogue system only passes on ids that were offered, which are the options' indices
        var option = entity.Comp.Steps[progress.Step].Options[int.Parse(args.Id, CultureInfo.InvariantCulture)];
        entity.Comp.Progress.Remove(args.Actor);

        var nextStep = progress.Step + 1;
        if (nextStep < entity.Comp.Steps.Count)
        {
            TryAsk(entity, args.Actor, nextStep, option.Reply);
            return;
        }

        var finishedEvent = new KsConversationFinishedEvent(args.Actor);
        RaiseLocalEvent(entity.Owner, ref finishedEvent);
    }

    [SubscribeLocalEvent]
    private void OnClosed(Entity<KsConversationComponent> entity, ref McqDialogueClosedEvent args)
    {
        // Each answer is followed by a close of the dialogue it answered, by which time the next one is current
        if (IsCurrent(entity, args.Actor, args.Dialogue, out _))
            entity.Comp.Progress.Remove(args.Actor);
    }

    /// <remarks>
    ///     The engine leaves a detached body's UIs open on the server, so nothing else would close the dialogue.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        var conversationEnumerator = AllEntityQuery<KsConversationComponent>();
        while (conversationEnumerator.MoveNext(out var conversationComponent))
        {
            if (conversationComponent.Progress.Remove(args.Entity, out var progress))
                _mcqDialogueSystem.CloseDialogue(progress.DialogueUid);
        }
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsConversationComponent> entity, ref ComponentShutdown args)
    {
        foreach (var progress in entity.Comp.Progress.Values)
            _mcqDialogueSystem.CloseDialogue(progress.DialogueUid);

        entity.Comp.Progress.Clear();
    }

    private static bool IsCurrent(
        Entity<KsConversationComponent> entity,
        EntityUid userUid,
        EntityUid dialogueUid,
        out KsConversationProgress progress)
    {
        return entity.Comp.Progress.TryGetValue(userUid, out progress) && progress.DialogueUid == dialogueUid;
    }

    /// <param name="reply">Asked instead of the step's own prompt, if set.</param>
    /// <returns>False if the user already has a dialogue about this open.</returns>
    private bool TryAsk(Entity<KsConversationComponent> entity, EntityUid userUid, int step, LocId? reply)
    {
        var conversationStep = entity.Comp.Steps[step];
        var options = new List<McqDialogueData>(conversationStep.Options.Count);
        for (var index = 0; index < conversationStep.Options.Count; index++)
            options.Add(new McqDialogueData(conversationStep.Options[index].Text, index.ToString(CultureInfo.InvariantCulture)));

        var settings = entity.Comp.Settings.WithPrompt(reply ?? conversationStep.Prompt);
        if (_mcqDialogueSystem.StartDialogue(entity.Owner, userUid, options, settings) is not { } dialogueEntity)
            return false;

        entity.Comp.Progress[userUid] = new KsConversationProgress(step, dialogueEntity.Owner);
        return true;
    }
}
