using Jint.Native;

namespace Content.Server._KS14.Packet.Modules.Base;

[ModuleMethod("BasePacketModule")]
public sealed class SleepMethod : ModuleMethod
{
    public override PacketModule? Module { get; set; }

    public override Func<int, JsValue> ModuleExec { get; }

    public SleepMethod(PacketModule? module) : base(module)
    {
        Id = "sleep";
        Module = module;
        ModuleExec = ms => WaitFor(module!.PacketSystem.UntilAfter(ms));
    }
}
