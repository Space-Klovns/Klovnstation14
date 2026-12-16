using Content.Shared.Research.Components;

namespace Content.Server.Research.Systems;

public sealed partial class ResearchSystem
{
    /// <summary>
    /// Keep a catalogue's database independent of the server's collections. A client can switch
    /// servers, and registration merges into its old database before notifying it of the switch.
    /// Sharing the lists would otherwise copy technologies into the old server for free.
    /// </summary>
    public void KsSyncCatalogue(EntityUid uid)
    {
        if (!TryComp<ResearchClientComponent>(uid, out var client) ||
            !TryComp<TechnologyDatabaseComponent>(uid, out var local) ||
            !TryComp<TechnologyDatabaseComponent>(client.Server, out var server))
            return;

        local.MainDiscipline = server.MainDiscipline;
        local.CurrentTechnologyCards = new(server.CurrentTechnologyCards);
        local.SupportedDisciplines = new(server.SupportedDisciplines);
        local.UnlockedTechnologies = new(server.UnlockedTechnologies);
        local.UnlockedRecipes = new(server.UnlockedRecipes);
        Dirty(uid, local);
    }
}
