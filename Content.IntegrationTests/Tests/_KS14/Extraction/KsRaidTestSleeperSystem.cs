#nullable enable
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Marks a test NPC that goes to sleep as it is made, as mobs spawned by a dungeon do. Only what wakes it
///         afterwards is left to the population under test.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidTestSleeperComponent : Component;

public sealed partial class KsRaidTestSleeperSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    [SubscribeLocalEvent(after: [typeof(NPCSystem)])]
    private void OnMapInit(Entity<KsRaidTestSleeperComponent> ent, ref MapInitEvent args)
    {
        // The test assembly's systems are registered on both sides; NPCs, and their system, are the server's alone.
        if (_netManager.IsServer && TryComp<HTNComponent>(ent, out var htnComponent))
            EntityManager.System<NPCSystem>().SleepNPC(ent, component: htnComponent);
    }
}
