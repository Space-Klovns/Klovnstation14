using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Spawners.Components;

namespace Content.Server._KS14.Avaria;

/// <summary>Reuses Saltern's passenger and security spawn points until the hauler is mapped.</summary>
public sealed partial class KsAvariaPlaceholderMapSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded);
    }

    private void OnMapLoaded(PostGameMapLoad args)
    {
        if (args.GameMap.ID != "KsAvariaSaltern")
            return;

        var points = AllEntityQuery<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out _, out var spawn, out var transform))
        {
            if (transform.GridUid is not { } grid || !args.Grids.Contains(grid))
                continue;

            if (spawn.Job == "Passenger")
                spawn.Job = "KsAvariaCrew";
            else if (spawn.Job == "SecurityOfficer")
                spawn.Job = "KsAvariaSecurity";
        }
    }
}
