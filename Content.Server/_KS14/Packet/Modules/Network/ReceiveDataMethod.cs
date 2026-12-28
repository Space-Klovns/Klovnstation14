using Content.Server._KS14.Packet.Scripting;
using Jint.Native;

namespace Content.Server._KS14.Packet.Modules.Network;

[ModuleMethod("NetworkPacketModule")]
public sealed class ReceiveDataMethod : ModuleMethod
{
    public override PacketModule? Module { get; set; }

    public override Func<JsValue> ModuleExec { get; }

    /// <summary>
    /// What was sent to the executor and no script has taken yet.
    /// </summary>
    private readonly Queue<(object? Data, long Size)> _waiting = new();

    private long _waitingSize;

    public ReceiveDataMethod(PacketModule? module) : base(module)
    {
        Id = "data_receive";
        Module = module;
        ModuleExec = () => WaitFor(TryTake);
    }

    /// <param name="maxCount">How much there can be waiting.</param>
    /// <param name="maxSize">How large it can be together, as <see cref="ScriptData.GetSize"/> counts it.</param>
    /// <returns>False if there is no room for it.</returns>
    public bool TryAdd(object? data, int maxCount, long maxSize)
    {
        var size = ScriptData.GetSize(data);
        if (_waiting.Count >= maxCount || _waitingSize + size > maxSize)
            return false;

        _waiting.Enqueue((data, size));
        _waitingSize += size;
        return true;
    }

    private bool TryTake(out object? data)
    {
        var isWaiting = _waiting.TryDequeue(out var first);
        data = first.Data;
        _waitingSize -= first.Size;
        return isWaiting;
    }
}
