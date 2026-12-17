namespace Content.Server.Wires;

public sealed partial class WiresSystem
{
    /// <summary>Cuts a functioning wire as if it had failed, updating its action and any open panel.</summary>
    public bool KsTryMalfunction(EntityUid uid, WiresComponent wires)
    {
        var candidates = new List<Wire>();
        foreach (var wire in wires.WiresList)
        {
            if (!wire.IsCut && wire.Action != null)
                candidates.Add(wire);
        }

        _random.Shuffle(candidates);
        foreach (var wire in candidates)
        {
            if (!wire.Action!.Cut(EntityUid.Invalid, wire))
                continue;

            wire.IsCut = true;
            wire.Action.Update(wire);
            UpdateUserInterface(uid, wires);
            return true;
        }

        return false;
    }
}
