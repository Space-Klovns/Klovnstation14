using Content.Server._KS14.Packet.Scripting;
using Jint.Native;

namespace Content.Server._KS14.Packet.Modules;

/// <summary>
/// Used for properly loading methods into JINT engine, while also handling dependencies and async operations
/// </summary>
public abstract class ModuleMethod
{
    public abstract PacketModule? Module { get; set; }

    public string Id = "method";

    public abstract object ModuleExec { get; }

    public ModuleMethod(PacketModule? module) { }

    /// <summary>
    /// What a method returns for the script to await.
    /// </summary>
    protected JsValue WaitFor(TryEndWait tryEnd)
    {
        return Module?.PacketSystem.WaitFor(Module.Executor, tryEnd) ?? JsValue.Undefined;
    }
}
