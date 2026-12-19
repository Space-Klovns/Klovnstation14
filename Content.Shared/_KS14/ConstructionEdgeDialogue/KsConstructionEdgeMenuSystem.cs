namespace Content.Shared._KS14.ConstructionEdgeDialogue;

/// <summary>
///     Handles a pick in the construction edge menu on both sides, so what other systems offer in it, as attaching what
///         is held or tending wounds, is predicted. Edges themselves are construction's, which only the server runs.
/// </summary>
public sealed partial class KsConstructionEdgeMenuSystem : EntitySystem
{
    /// <summary>
    ///     Prefix of an option's id that is one of the current node's edges, by index.
    /// </summary>
    public const string EdgePrefix = "edge:";

    [SubscribeLocalEvent]
    private void OnSelect(Entity<ConstructionEdgeDialogueComponent> entity, ref KsConstructionEdgeMenuSelectMessage args)
    {
        if (args.Id.StartsWith(EdgePrefix))
        {
            var edgeEv = new KsConstructionEdgeMenuEdgePickedEvent(args.Actor, args.Id);
            RaiseLocalEvent(entity, ref edgeEv);
            return;
        }

        var ev = new KsConstructionEdgeMenuExtraSelectedEvent(args.Actor, args.Id);
        RaiseLocalEvent(entity, ref ev);
    }
}
