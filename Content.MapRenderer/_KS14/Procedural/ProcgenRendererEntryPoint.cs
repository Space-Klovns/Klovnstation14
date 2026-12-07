using System;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.MapRenderer._KS14.Procedural;

/// <summary>Compatibility only for explicitly requested diagnostic renderer sessions.</summary>
public sealed class ProcgenRendererEntryPoint : GameShared
{
    public override void Init()
    {
        base.Init();
        var factory = IoCManager.Resolve<IComponentFactory>();
        // The current private NPC prototype bundle references these unavailable server-only
        // behaviors. They have no visual/physical role in the department examples. Keep the
        // exception explicit and local; never ignore arbitrary missing room components.
        foreach (var name in new[] { "NpcAvoidsTileDanger", "NpcBuddyAid", "NpcExecutioner", "NpcFocusFire", "NpcGrenadePusher", "NpcGrenadeThrower", "NpcInternalsUser", "NpcRecovery", "NpcStopDropRoll", "NpcSuppressor" })
        {
            if (factory.GetComponentAvailability(name) != ComponentAvailability.Unknown) continue;
            factory.RegisterIgnore(name);
            Console.WriteLine("Procgen renderer compatibility: ignored unavailable NPC-only component " + name);
        }
    }
}
