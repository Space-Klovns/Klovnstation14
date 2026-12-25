using System.Threading.Tasks;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared._KS14.Packets.Widgets;

namespace Content.Server._KS14.Packet.Modules.Base;

[ModuleMethod("BasePacketModule")]
public sealed class InitWidgetMethod : ModuleMethod
{
    public override PacketModule? Module { get; set; }

    public override Action<Widget> ModuleExec { get; }

    private void Func(Widget widget)
    {
        if (Module is not {  } module)
            return;

        var executorComponent = module.Executor.Comp1;
        if (!executorComponent.Widgets.ContainsKey(widget.Id) && executorComponent.Widgets.Count >= executorComponent.MaxWidgetCount)
        {
            module.Log(LogState.Error, "executor-log-widget-limit");
            return;
        }

        if (!module.PacketSystem.TryCopyWidgetElement(module.Executor.Comp1, widget, out var copy))
        {
            module.Log(LogState.Error, "executor-log-widget-too-large");
            return;
        }

        executorComponent.Widgets[widget.Id] = widget;
        module.PacketSystem.TryWrapSystemCall(() => module.PacketSystem.UserInterfaceSystem.ServerSendUiMessage(
            module.Executor.Owner,
            ExecutorUiKey.Key,
            new WidgetSendMessage(copy)));
    }

    public InitWidgetMethod(PacketModule? module) : base(module)
    {
        Id = "init_widget";
        Module = module;
        ModuleExec = Func;
    }
}
