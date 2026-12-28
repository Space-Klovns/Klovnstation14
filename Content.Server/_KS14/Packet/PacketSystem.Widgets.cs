using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Scripting;
using Content.Shared._KS14.Packets.BUI;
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
        return TryCopyWidgetElement(executor, element, out copy, out _);
    }

    /// <inheritdoc cref="TryCopyWidgetElement{T}(PacketExecutorComponent, T, out T?)"/>
    public bool TryCopyWidgetElement<T>(PacketExecutorComponent executor, T element, [NotNullWhen(returnValue: true)] out T? copy, out WidgetSize size) where T : WidgetElement
    {
        copy = WidgetTree.Copy(element, executor.MaxWidgetDepth, GetMaxWidgetSize(executor), out size);
        return copy != null;
    }

    private static WidgetSize GetMaxWidgetSize(PacketExecutorComponent executor)
    {
        return new WidgetSize(executor.MaxWidgetElements, executor.MaxWidgetText);
    }

    /// <summary>
    /// Has a widget sent to clients at the end of the tick.
    /// </summary>
    /// <param name="copy">Made with <see cref="TryCopyWidgetElement{T}(PacketExecutorComponent, T, out T?)"/>.</param>
    public void QueueWidget(PacketExecutorComponent executor, Widget copy)
    {
        executor.WidgetMessages.Add(copy.Id, new WidgetSendMessage(copy));
    }

    /// <summary>
    /// Has a changed element sent to clients at the end of the tick. All of them together may be as large as one widget.
    /// </summary>
    /// <inheritdoc cref="QueueWidget"/>
    public bool TryQueueWidgetElement(PacketExecutorComponent executor, WidgetElement copy, WidgetSize size)
    {
        return executor.WidgetMessages.TryAdd(copy.Id, size, new WidgetUpdateElementMessage(copy), GetMaxWidgetSize(executor));
    }

    /// <summary>
    /// Makes the text edits' contents a client sent with a button click available to the script, as VAR_ variables.
    /// </summary>
    /// <returns>False if the client sent more than the executor accepts. Nothing is loaded then.</returns>
    private bool TryLoadArguments(Entity<PacketExecutorComponent> ent, ScriptEngine engine, Dictionary<string, string>? arguments)
    {
        if (arguments == null
            || arguments.Count > ent.Comp.MaxWidgetArguments
            || arguments.Values.Any(value => value == null || value.Length > ent.Comp.MaxWidgetArgumentLength))
        {
            AddLog(ent, Loc.GetString("executor-log-widget-arguments-too-long"));
            return false;
        }

        // Variables stay in the engine for the round, so a client can't make up names for them.
        var known = arguments.Where(argument => TryFindWidgetElement<WidgetTextEdit>(ent, argument.Key, out _)).ToArray();

        // The script can have a setter for one.
        RunScript(ent,
            engine,
            running =>
            {
                foreach (var (name, value) in known)
                {
                    running.Jint.SetValue("VAR_" + name, value);
                }
            },
            byPlayer: true);

        return true;
    }
}
