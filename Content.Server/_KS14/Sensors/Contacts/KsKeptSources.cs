namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     Which of a record's sources are kept. Ancient ones aren't, except the freshest, for attribution,
///         and the freshest emitter-class source: it carries the record's heard
///         classification (see <see cref="KsContactRules.PickEmissionIdentity"/>), and a fresher non-emitter
///         co-tracker (an ally's IRST relay, say) must not strip a designated
///         emitter down to an anonymous EMITTER row.
///     Every source has to be considered before any is judged.
/// </summary>
public struct KsKeptSources(TimeSpan oldest)
{
    private readonly TimeSpan _oldest = oldest;
    private (EntityUid Sensor, TimeSpan Seen) _freshest = (EntityUid.Invalid, TimeSpan.MinValue);
    private (EntityUid Sensor, TimeSpan Seen) _freshestEmitter = (EntityUid.Invalid, TimeSpan.MinValue);

    public void Consider(KsSourceRecord source)
    {
        if (source.LastSeen > _freshest.Seen)
            _freshest = (source.Sensor, source.LastSeen);

        if (KsContactRules.IsEmitterClass(source.Type) && source.LastSeen > _freshestEmitter.Seen)
            _freshestEmitter = (source.Sensor, source.LastSeen);
    }

    public readonly bool Keeps(KsSourceRecord source)
    {
        return source.LastSeen >= _oldest
            || source.Sensor == _freshest.Sensor
            || source.Sensor == _freshestEmitter.Sensor;
    }
}
