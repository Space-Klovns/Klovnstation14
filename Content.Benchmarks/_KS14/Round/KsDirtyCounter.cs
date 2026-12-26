#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.Benchmarks._KS14.Round;

/// <summary>Which networked components are changed, and so sent, tick by tick.</summary>
public sealed class KsDirtyCounter
{
    private readonly IEntityManager _entities;
    private readonly List<Entity<MetaDataComponent>> _dirtied = new(4096);
    private readonly Dictionary<Type, long> _components = new();
    private GameTick _tick;

    public long Entities, Created;
    public bool Running;

    public KsDirtyCounter(IEntityManager entities)
    {
        _entities = entities;
        entities.EntityDirtied += entity =>
        {
            if (Running)
                _dirtied.Add(entity);
        };
    }

    public void BeforeTick(GameTick tick) => _tick = tick;

    public void AfterTick()
    {
        foreach (var (uid, meta) in _dirtied)
        {
            if (meta.EntityDeleted)
                continue;

            // A new entity is all new; counting its components would bury what changes on living ones.
            if (meta.CreationTick >= _tick)
            {
                Created++;
                continue;
            }

            Entities++;
            foreach (var (_, component) in _entities.GetNetComponents(uid))
            {
                if (component.LastModifiedTick < _tick)
                    continue;

                var type = component.GetType();
                _components[type] = _components.GetValueOrDefault(type) + 1;
            }
        }

        _dirtied.Clear();
    }

    public IEnumerable<(Type Component, long Count)> Top(int count) =>
        _components.OrderByDescending(p => p.Value).Take(count).Select(p => (p.Key, p.Value));
}
