using Content.Server._KS14.Packet.Components;
using Content.Shared.DeviceLinking;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet;

/// <summary>
/// This system is used for handling executor's ports to execute methods
/// </summary>
public sealed partial class PacketSystem
{
    /// <summary>
    /// Initializes ports for executor based on port naming and count.
    /// </summary>
    /// <param name="ent"></param>
    private void InitializePorts(Entity<PacketExecutorComponent> ent)
    {
        List<ProtoId<SinkPortPrototype>> ports = [];

        for (var i = 0; i < ent.Comp.PortCount; i++)
        {
            if (!_prototypeManager.TryIndex<SinkPortPrototype>(ent.Comp.SignalPortNaming + i, out var port))
                continue;

            ports.Add(port);
        }

        _deviceLinkSystem.EnsureSinkPorts(ent, ports.ToArray());
    }

    /// <summary>
    /// Links function to sink port, replacing the one it had.
    /// </summary>
    /// <param name="port"></param>
    /// <param name="funName"></param>
    /// <param name="ent"></param>
    public void RegisterSignalMethod(ProtoId<SinkPortPrototype> port, string funName, Entity<PacketExecutorComponent> ent)
    {
        // A killed script finishes what it is in the middle of, off the main thread. It must not make a new engine.
        if (!_executorEntities.TryGetValue(ent, out var engine))
            return;

        var value = engine.GetValue(funName);

        ent.Comp.ListeningPorts[port] = value;
    }

    /// <summary>
    /// Activates function on signal (if any)
    /// </summary>
    /// <param name="port"></param>
    /// <param name="ent"></param>
    private void OnSignal(ProtoId<SinkPortPrototype> port, Entity<PacketExecutorComponent> ent)
    {
        if (!ent.Comp.ListeningPorts.TryGetValue(port, out var func))
            return;

        var engine = EnsureEngine(ent);

        // The sender still has other sinks to signal, so a failing script must not throw through it.
        try
        {
            engine.Invoke(func);
        }
        catch (Exception e)
        {
            LogScriptError(ent, e);
        }
    }

    private void InvokeAction(string func, Entity<PacketExecutorComponent> ent)
    {
        ExecuteCommand(func + "();", ent);
    }
}
