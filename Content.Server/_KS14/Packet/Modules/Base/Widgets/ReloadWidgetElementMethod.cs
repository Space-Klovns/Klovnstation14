using System.Threading.Tasks;
using Content.Shared._KS14.Packets.Widgets;

namespace Content.Server._KS14.Packet.Modules.Base;

[ModuleMethod("BasePacketModule")]
public sealed class ReloadWidgetElementMethod : ModuleMethod
{
    public override PacketModule? Module { get; set; }

    public override Action<WidgetElement> ModuleExec { get; }

    private void Func(WidgetElement element)
    {
        if (Module is not {  } module)
            return;

        if (!module.PacketSystem.TryCopyWidgetElement(module.Executor.Comp1, element, out var copy, out var size))
        {
            module.Log(LogState.Error, "executor-log-widget-too-large");
            return;
        }

        if (!module.PacketSystem.TryQueueWidgetElement(module.Executor.Comp1, copy, size))
            module.Log(LogState.Error, "executor-log-widget-updates-limit");
    }

    public ReloadWidgetElementMethod(PacketModule? module) : base(module)
    {
        Id = "update_element";
        Module = module;
        ModuleExec = Func;
    }
}
