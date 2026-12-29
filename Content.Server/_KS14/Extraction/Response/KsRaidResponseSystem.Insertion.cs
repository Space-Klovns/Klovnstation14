using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidResponseSystem
{
    private readonly HashSet<Vector2i> _arrivalTiles = new();

    /// <summary>
    ///     The insertion sites the raid map's response would use if it opened now; empty without a response.
    /// </summary>
    public List<KsRaidResponseSite> PickSites(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || !_raidMapQuery.TryComp(raidMapUid, out var raidMapComponent)
            || !_responseQuery.TryComp(stateComponent.RuleUid, out var responseComponent))
            return new List<KsRaidResponseSite>();

        return _raidResponseSiteSystem.PickSites((raidMapUid, stateComponent, raidMapComponent), responseComponent);
    }

    /// <summary>
    ///     The squads step out of the rifts.
    /// </summary>
    private void Arrive(Entity<KsRaidResponseStateComponent, KsRaidMapComponent> raid, KsRaidResponseComponent responseComponent)
    {
        var stateComponent = raid.Comp1;
        var now = _gameTiming.CurTime;
        var members = 0;

        _gridQuery.TryComp(raid.Comp2.GridUid, out var gridComponent);
        foreach (var site in stateComponent.Sites)
        {
            if (site.RiftUid is { } riftUid)
                QueueDel(riftUid);

            site.RiftUid = null;
            if (gridComponent == null)
                continue;

            var grid = new Entity<MapGridComponent>(raid.Comp2.GridUid, gridComponent);
            var squad = new KsRaidResponseSquad();
            _arrivalTiles.Clear();
            for (var index = 0; index < responseComponent.Squad.Count; index++)
            {
                // Picked when the rifts opened: whoever stepped onto the tile since keeps it, and the member takes the
                // nearest free tile of the site instead, or stays away.
                var preferredTile = index < site.Tiles.Count ? site.Tiles[index] : site.Anchor;
                if (FindArrivalTile(raid.Comp2, grid, site.Anchor, preferredTile, responseComponent.SquadSpread) is not { } tile)
                {
                    Log.Debug($"Raid response member {responseComponent.Squad[index]} found no free tile near {site.Anchor}.");
                    continue;
                }

                _arrivalTiles.Add(tile);
                var coordinates = _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, tile);
                if (_raidPopulationSystem.SpawnMember(responseComponent.Squad[index], coordinates, out _) is { } memberUid)
                {
                    _raidPopulationSystem.PrepareNpc(memberUid);
                    squad.Members.Add(memberUid);
                }

                if (responseComponent.ArrivalEffect is { } arrivalEffect)
                    SpawnAtPosition(arrivalEffect, coordinates);
            }

            _audioSystem.PlayPvs(responseComponent.ArrivalSound, _mapSystem.GridTileToLocal(raid.Comp2.GridUid, gridComponent, site.Anchor));
            if (squad.Members.Count == 0)
                continue;

            // Left to find each other, one that walks out of the others' sight first would found a squad of its own.
            _npcSquadSystem.FormSquad(squad.Members);
            stateComponent.Squads.Add(squad);
            members += squad.Members.Count;
        }

        stateComponent.DeployedAt = now;
        stateComponent.NextOrder = now;
        stateComponent.NextCheck = now;
        stateComponent.Phase = stateComponent.Squads.Count > 0 ? KsRaidResponsePhase.Deployed : KsRaidResponsePhase.Holding;

        var ev = new KsRaidResponseInsertedEvent(stateComponent.RuleUid, raid.Owner, stateComponent.Squads.Count, members);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     <paramref name="preferredTile"/> if it is still free, else the free reachable tile nearest it within
    ///         <paramref name="spread"/> of the site's anchor; none taken by another member arriving now.
    /// </summary>
    private Vector2i? FindArrivalTile(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid, Vector2i anchor, Vector2i preferredTile, int spread)
    {
        if (!_arrivalTiles.Contains(preferredTile) && _raidResponseSiteSystem.IsTileFree(grid, preferredTile))
            return preferredTile;

        Vector2i? best = null;
        var bestDistance = float.MaxValue;
        for (var x = anchor.X - spread; x <= anchor.X + spread; x++)
        {
            for (var y = anchor.Y - spread; y <= anchor.Y + spread; y++)
            {
                var tile = new Vector2i(x, y);
                var distance = (tile - preferredTile).LengthSquared;
                if (distance > bestDistance
                    || distance == bestDistance && best is { } current && KsTileOrder.Compare(tile, current) > 0
                    || _arrivalTiles.Contains(tile)
                    || !raidMapComponent.Distance.ContainsKey(tile)
                    || !_raidResponseSiteSystem.IsTileFree(grid, tile))
                    continue;

                best = tile;
                bestDistance = distance;
            }
        }

        return best;
    }
}
