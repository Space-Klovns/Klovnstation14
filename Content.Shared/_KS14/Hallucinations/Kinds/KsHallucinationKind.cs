namespace Content.Shared._KS14.Hallucinations.Kinds;

/// <summary>
///     What a <see cref="KsHallucinationPrototype"/> does. A new kind is a data class deriving from
///         <see cref="KsHallucinationKindBase{T}"/> and a client handler of its <see cref="KsPlayHallucinationEvent{T}"/>.
/// </summary>
[ImplicitDataDefinitionForInheritors]
public abstract partial class KsHallucinationKind
{
    /// <summary>
    ///     Broadcasts the <see cref="KsPlayHallucinationEvent{T}"/> of this kind's own type.
    /// </summary>
    public abstract void RaisePlayEvent(IEntityManager entityManager, KsPrivateHallucinationEvent message);
}

public abstract partial class KsHallucinationKindBase<T> : KsHallucinationKind where T : KsHallucinationKindBase<T>
{
    public override void RaisePlayEvent(IEntityManager entityManager, KsPrivateHallucinationEvent message)
    {
        if (this is not T kind)
            return;

        var ev = new KsPlayHallucinationEvent<T>(kind, message);
        entityManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }
}

/// <summary>
///     Raised by broadcast on the client that was told to perceive something.
/// </summary>
[ByRefEvent]
public readonly record struct KsPlayHallucinationEvent<T>(T Kind, KsPrivateHallucinationEvent Message)
    where T : KsHallucinationKindBase<T>;
