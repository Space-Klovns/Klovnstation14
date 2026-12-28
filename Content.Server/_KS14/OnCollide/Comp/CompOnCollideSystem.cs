using Content.Shared.Throwing;
using Content.Shared.Tag;
using Robust.Shared.Serialization.Manager;
using Content.Shared.Projectiles;

namespace Content.Server._KS14.OnCollide.Comp
{
    public sealed partial class CompOnCollideSystem : EntitySystem
    {
        [Dependency] private IComponentFactory _componentFactory = default!;
        [Dependency] private ISerializationManager _serializationManager = default!;
        [Dependency] private TagSystem _tagSystem = default!;

        [SubscribeLocalEvent]
        private void OnAddCompLand(EntityUid uid, AddCompOnCollideComponent component, ref LandEvent args)
        {
            RemCompDeferred<AddCompOnCollideComponent>(uid);
        }

        // By the hit, not by a contact: a fast round is made to hit what is on its way before physics moves it
        //      (KsRayCollisionSystem), and one that goes through can be past the thing without ever touching it.
        [SubscribeLocalEvent]
        private void OnAddCompProjectileHit(Entity<AddCompOnCollideComponent> entity, ref ProjectileHitEvent args)
        {
            var otherEnt = args.Target;

            foreach (var (tag, components) in entity.Comp.TaggedComponents)
            {
                if (!_tagSystem.HasTag(otherEnt, tag))
                    continue;

                foreach (var (name, data) in components)
                {
                    var newComp = (Component)_componentFactory.GetComponent(name);

                    if (HasComp(otherEnt, newComp.GetType()))
                        continue;

                    var temp = (object)newComp;
                    _serializationManager.CopyTo(data.Component, ref temp);
                    AddComp(otherEnt, (Component)temp!);
                }
            }
        }

        [SubscribeLocalEvent]
        private void OnRemCompLand(EntityUid uid, RemoveCompOnCollideComponent component, ref LandEvent args)
        {
            RemCompDeferred<RemoveCompOnCollideComponent>(uid);
        }

        [SubscribeLocalEvent]
        private void OnRemCompProjectileHit(Entity<RemoveCompOnCollideComponent> entity, ref ProjectileHitEvent args)
        {
            var otherEnt = args.Target;

            foreach (var (tag, components) in entity.Comp.TaggedComponents)
            {
                if (!_tagSystem.HasTag(otherEnt, tag))
                    continue;

                foreach (var (name, data) in components)
                {
                    var newComp = (Component)_componentFactory.GetComponent(name);

                    RemComp(otherEnt, newComp.GetType());
                }
            }
        }
    }
}
