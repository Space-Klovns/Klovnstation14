using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.Packet.Components;
using Content.Shared._KS14.Packets.Widgets;

namespace Content.Server._KS14.Packet;

public sealed partial class PacketSystem
{
    public bool TryFindWidgetElement<T>(Entity<PacketExecutorComponent> ent, string id, [NotNullWhen(returnValue: true)] out T? widgetElement) where T : WidgetElement
    {
        widgetElement = null;
        foreach (var widget in ent.Comp.Widgets.Values)
        {
            widgetElement = WidgetTree.Find<T>(widget, id, ent.Comp.MaxWidgetDepth, ent.Comp.MaxWidgetElements);
            if (widgetElement != null)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Copies a script's widget or element for sending it to clients, if it is within the executor's limits.
    /// </summary>
    public bool TryCopyWidgetElement<T>(PacketExecutorComponent executor, T element, [NotNullWhen(returnValue: true)] out T? copy) where T : WidgetElement
    {
        copy = WidgetTree.Copy(element, executor.MaxWidgetDepth, executor.MaxWidgetElements);
        return copy != null;
    }

    /// <summary>
    /// Makes the text edits' contents a client sent with a button click available to the script, as VAR_ variables.
    /// </summary>
    /// <returns>False if the client sent more than the executor accepts. Nothing is loaded then.</returns>
    private bool TryLoadArguments(Entity<PacketExecutorComponent> ent, Dictionary<string, string>? arguments)
    {
        if (arguments == null
            || arguments.Count > ent.Comp.MaxWidgetArguments
            || arguments.Values.Any(value => value == null || value.Length > ent.Comp.MaxWidgetArgumentLength))
        {
            ent.Comp.Log += Loc.GetString("executor-log-widget-arguments-too-long") + '\n';
            return false;
        }

        var engine = EnsureEngine(ent);

        foreach (var (name, value) in arguments)
        {
            // Variables stay in the engine for the round, so a client can't make up names for them.
            if (TryFindWidgetElement<WidgetTextEdit>(ent, name, out _))
                engine.SetValue("VAR_" + name, value);
        }

        return true;
    }
}
