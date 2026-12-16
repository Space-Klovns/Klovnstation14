using Content.Server.Power.EntitySystems;
using Content.Server.Research.Systems;
using Content.Shared._KS14.Avaria;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Avaria;

[RegisterComponent]
public sealed partial class KsResearchCatalogueComponent : Component { }

public sealed partial class KsResearchCatalogueSystem : EntitySystem
{
    [Dependency] private ResearchSystem _research = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsResearchCatalogueComponent, BeforeActivatableUIOpenEvent>(OnOpen);
        SubscribeLocalEvent<KsResearchCatalogueComponent, KsResearchPurchaseMessage>(OnPurchase);
        SubscribeLocalEvent<KsResearchCatalogueComponent, ResearchServerPointsChangedEvent>(OnPoints);
        SubscribeLocalEvent<KsResearchCatalogueComponent, ResearchRegistrationChangedEvent>(OnRegistration);
        SubscribeLocalEvent<KsResearchCatalogueComponent, TechnologyDatabaseModifiedEvent>(OnDatabase);
    }

    private void OnOpen(EntityUid uid, KsResearchCatalogueComponent comp, BeforeActivatableUIOpenEvent args) => Refresh(uid);
    private void OnPoints(EntityUid uid, KsResearchCatalogueComponent comp, ref ResearchServerPointsChangedEvent args) => Refresh(uid);
    private void OnRegistration(EntityUid uid, KsResearchCatalogueComponent comp, ref ResearchRegistrationChangedEvent args) => Refresh(uid);
    private void OnDatabase(EntityUid uid, KsResearchCatalogueComponent comp, ref TechnologyDatabaseModifiedEvent args) => Refresh(uid);

    private void OnPurchase(EntityUid uid, KsResearchCatalogueComponent comp, KsResearchPurchaseMessage args)
    {
        _research.KsSyncCatalogue(uid);
        if (this.IsPowered(uid, EntityManager) && _prototypes.TryIndex(args.Technology, out var tech) &&
            _research.UnlockTechnology(uid, tech, args.Actor) &&
            _research.TryGetClientServer(uid, out var server, out var serverComp, null) &&
            TryComp<TechnologyDatabaseComponent>(server, out var serverDb))
        {
            foreach (var recipe in tech.RecipeUnlocks)
                foreach (var client in serverComp.Clients)
                    if (TryComp<TechnologyDatabaseComponent>(client, out var clientDb))
                        _research.AddLatheRecipe(client, recipe, clientDb);
            Dirty(server.Value, serverDb);
            var ev = new TechnologyDatabaseModifiedEvent();
            RaiseLocalEvent(server.Value, ref ev);
        }
        Refresh(uid);
    }

    private void Refresh(EntityUid uid)
    {
        _research.KsSyncCatalogue(uid);
        var connected = _research.TryGetClientServer(uid, out _, out var server, null);
        var technologies = new List<ProtoId<TechnologyPrototype>>();
        if (connected)
            foreach (var tech in _research.GetAvailableTechnologies(uid))
                technologies.Add(tech.ID);
        _ui.SetUiState(uid, KsResearchCatalogueUiKey.Key, new KsResearchCatalogueState(server?.Points ?? 0, connected, technologies));
    }
}
