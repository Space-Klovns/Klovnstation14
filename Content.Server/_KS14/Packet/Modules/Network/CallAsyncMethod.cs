using Content.Server._KS14.Packet.States;
using Jint.Native;

namespace Content.Server._KS14.Packet.Modules.Network;

[ModuleMethod("NetworkPacketModule")]
public sealed class CallAsyncMethod : ModuleMethod
{
    public override PacketModule? Module { get; set; }

    public override Func<int, string, DeviceCall, JsValue> ModuleExec { get; }

    private void Func(int frequency, string address, DeviceCall call)
    {
        if (Module is not NetworkPacketModule module)
            return;

        if (!module.PacketSystem.TryGetReceiver((module.Executor.Owner, module.Executor.Comp2),
                frequency,
                address,
                out var receiver))
        {
            module.Log(LogState.Error, "executor-log-no-device");
            return;
        }

        call.UpdateCall(receiver, module.PacketSystem, module.EntityManager, module.PrototypeManager, module.Executor.Comp1);
    }

    public CallAsyncMethod(PacketModule? module) : base(module)
    {
        Id = "call_async";
        Module = module;
        ModuleExec = (frequency, address, call) =>
        {
            try
            {
                Func(frequency, address, call);
            }
            catch (Exception exception)
            {
                return module!.PacketSystem.Refuse(module.Executor, exception);
            }

            return WaitFor(module!.PacketSystem.UntilNextTick());
        };
    }
}
