using System.Threading;
using Content.Server._KS14.Packet.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Packet.Modules;

/// <summary>
/// Modules. They contain methods for specific machinery (i.e Lathes).
/// Fully hardcoded.
/// </summary>
public abstract class PacketModule
{
    /// <summary>
    /// Executor assigned to this module.
    /// </summary>
    public Entity<PacketExecutorComponent, PacketNetworkComponent?> Executor;

    /// <summary>
    /// Crucial dependencies that are used globally
    /// </summary>
    public EntityManager EntityManager;
    public IPrototypeManager PrototypeManager;
    public PacketSystem PacketSystem;

    public PacketModule(EntityManager manager, IPrototypeManager protoMan, PacketSystem packet)
    {
        EntityManager = manager;
        PrototypeManager = protoMan;
        PacketSystem = packet;
    }

    #region Log system.

    public void Log(LogState state, object msg)
    {
        var stringState = "";

        switch (state)
        {
            case LogState.Info:
                stringState = "[@]: ";
                break;
            case LogState.Warning:
                stringState = "[?]: ";
                break;
            case LogState.Error:
                stringState = "[!]: ";
                break;
            case LogState.Debug:
                stringState = "[>]: ";
                break;
        }

        if (state == LogState.Debug && !Executor.Comp1.DebugState)
            return;

        // The modules pass locale ids, scripts whatever they like: asked for as an id, that would warn of it missing.
        var text = msg.ToString() ?? "executor-log-invalid";
        if (Loc.TryGetString(text, out var localised))
            text = localised;

        PacketSystem.AddLog(Executor.Comp1, stringState + text);
    }

}

public enum LogState
{
    Info,
    Warning,
    Error,
    Debug
}
    #endregion
