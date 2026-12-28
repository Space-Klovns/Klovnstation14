using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Scripting;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceLinking;
using Content.Shared.Trigger.Systems;
using Jint;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet;

/// <summary>
/// This handles most of JINT operations (since some are handled in Modules subclass).
/// Responsible for execution and engine initialization
/// </summary>
public sealed partial class PacketSystem
{
    /// <summary>
    /// Active executor entities. Normally spawned entities wont have engines.
    /// Entity will receive and cache jint engine only after first execution.
    /// Packets use their own engine.
    /// </summary>
    private Dictionary<Entity<PacketExecutorComponent>, ScriptEngine> _executorEntities = new();

    /// <summary>
    /// Tries to execute current code. Accounts for cooldown and max command length.
    /// </summary>
    /// <param name="command"></param>
    /// <param name="executor"></param>
    /// <param name="actor"></param>
    public bool TryExecute(string command, Entity<PacketExecutorComponent> executor, EntityUid actor)
    {
        if (_gameTiming.CurTime < executor.Comp.NextExecutionTime)
        {
            _audioSystem.PlayEntity(executor.Comp.ExecutionFailSound,actor, executor);
            return false;
        }

        if (!CheckCommandLength(command, executor))
            return false;

        ResetListeners(executor);
        RunScript(executor, EnsureEngine(executor), engine => engine.Evaluate(command), byPlayer: true);
        executor.Comp.NextExecutionTime = _gameTiming.CurTime + executor.Comp.ExecutionCooldown;

        return true;
    }

    /// <summary>
    /// Whether the executor takes code this long. Logs it if not.
    /// </summary>
    private bool CheckCommandLength(string command, Entity<PacketExecutorComponent> executor)
    {
        if (command.Length < executor.Comp.MaxCommandLength)
            return true;

        AddLog(executor, Loc.GetString("executor-log-code-too-long"));
        return false;
    }

    /// <summary>
    /// Forgets the ports and frequencies the last program set up, for the next one to set up its own.
    /// Not for code run as part of a program, such as a widget button's method.
    /// </summary>
    private void ResetListeners(Entity<PacketExecutorComponent> executor)
    {
        executor.Comp.ListeningPorts.Clear();
        if (TryComp<PacketNetworkComponent>(executor, out var receiver))
            ReloadFrequencies((executor, receiver));
    }

    /// <summary>
    /// Kills everything the executor is running. The next execution gets a new engine, because the old one would
    /// resume the killed scripts with it.
    /// </summary>
    private void Cancel(Entity<PacketExecutorComponent> executor)
    {
        RemoveEngine(executor);
    }

    /// <summary>
    /// Forgets the executor's engine, with everything that belongs to it. Its scripts that wait never go on.
    /// </summary>
    /// <returns>The removed engine, null if there was none.</returns>
    private ScriptEngine? RemoveEngine(Entity<PacketExecutorComponent> executor)
    {
        executor.Comp.ListeningPorts.Clear(); // They hold the engine's functions.
        _modules.Remove(executor);
        _methods.Remove(executor);

        if (!_executorEntities.Remove(executor, out var engine))
            return null;

        if (engine.Runs.Any(run => run is { Parked: false, Waits.Count: > 0 }))
            AddLog(executor, new OperationCanceledException().Message);

        foreach (var run in engine.Runs)
        {
            run.Waits.Clear(); // It may be running right now.
        }

        return engine;
    }

    public bool HasEngine(Entity<PacketExecutorComponent> executor)
    {
        return TryGetEngine(executor, out _);
    }

    public bool TryGetEngine(Entity<PacketExecutorComponent> executor, [NotNullWhen(true)] out ScriptEngine? engine)
    {
        return _executorEntities.TryGetValue(executor, out engine);
    }

    /// <summary>
    /// The executor's engine, made with its modules, ports and constants if it has none. That takes several milliseconds,
    /// so only a player's program does it: whatever else runs scripts needs a program to have been run before.
    /// </summary>
    private ScriptEngine EnsureEngine(Entity<PacketExecutorComponent> executor)
    {
        if (_executorEntities.TryGetValue(executor, out var existing))
            return existing;

        InitializeModules(executor);
        InitializePorts(executor);

        var limits = new ScriptLimits(executor.Comp.MaximumExecutionStatements,
            executor.Comp.MemoryAllocation,
            executor.Comp.EngineMemoryAllocation,
            executor.Comp.StepTimeLimit,
            executor.Comp.MaxGivenSize);

        var constants = new List<(string Name, object Value)>();
        if (TryComp<PacketNetworkComponent>(executor, out var receiver))
        {
            constants.Add(("SELF_FREQ", GetFrequency(receiver.Frequency)));
            constants.Add(("SELF_ADD", receiver.Address));
        }

        ScriptEngine engine = default!;
        var thread = new ScriptThread();
        thread.Run(() =>
        {
            engine = new ScriptEngine(limits,
                thread,
                _scriptClock,
                newEngine =>
                {
                    foreach (var (name, value) in constants)
                    {
                        newEngine.Jint.SetValue(name, value);
                    }

                    LoadTypes(newEngine.Jint, _callTypes);
                    LoadTypes(newEngine.Jint, _widgetTypes);
                    LoadMethods(executor, newEngine);
                });
        });

        _executorEntities.Add(executor, engine);
        return engine;
    }

    /// <summary>
    /// Has the next execution make a new engine, with the executor's own modules, the basic one and all modules from item slots.
    /// </summary>
    /// <param name="ent"></param>
    /// <param name="slotsComponent"></param>
    private void ReloadEngine(Entity<PacketExecutorComponent> ent, ItemSlotsComponent slotsComponent)
    {
        DisposeEngine(ent);
        ent.Comp.SlotModules.Add("BasePacketModule"); // Basic firmware.

        foreach (var moduleSlot in slotsComponent.Slots.Values)
        {
            if (!TryComp<ExecutorModuleComponent>(moduleSlot.Item, out var moduleName))
                continue;

            ent.Comp.SlotModules.Add(moduleName.ModuleName);
        }

        InitializePorts(ent);
    }

    private void DisposeEngine(Entity<PacketExecutorComponent> ent)
    {
        ent.Comp.SlotModules.Clear();
        RemComp<DeviceLinkSinkComponent>(ent);
        RemoveEngine(ent)?.Dispose();
    }

    /// <summary>
    /// Declares methods in engine for them to be executable.
    /// </summary>
    /// <param name="ent"></param>
    private void LoadMethods(Entity<PacketExecutorComponent> ent, ScriptEngine engine)
    {
        foreach (var moduleName in ent.Comp.Modules.Union(ent.Comp.SlotModules))
        {
            if (!TryGetMethods(ent, moduleName, out var methods))
                continue;

            foreach (var method in methods)
            {
                engine.SetMethod(method.Id, engine.Thread.OnGameThread((Delegate)method.ModuleExec));
            }
        }
    }

    private static void LoadTypes(Engine engine, List<Type> types)
    {
        foreach (var type in types)
        {
            engine.SetValue(type.Name, TypeReference.CreateTypeReference(engine, type));
        }
    }
}
