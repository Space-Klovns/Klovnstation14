---
name: partial-prototypes
description: How partial prototypes work in this repo - the Partials folder and .partial.yml files, !PartialOnly, !Remove, !Clear, !Index, !CombineIndex, merge semantics, KsPartialPrototypes, and the required test. Use when changing, extending or removing part of an upstream prototype from a fork-owned file, or when a partial seems to do nothing or merges into the wrong prototype.
---

# partial-prototypes

§ numbers refer to sections of CLAUDE.md.

## Partial prototypes: change an upstream prototype without editing its file

A partial prototype has the same kind and id as an existing one and is merged into it, instead of failing the load as `Duplicate ID`. Use it to add to or take from an upstream prototype from a fork-owned file, with nothing to conflict on the next merge.

**Put it in a folder named `Partials`, or name the file `*.partial.yml`**, anywhere below `Resources/Prototypes/`, subfolders included: `Prototypes/_KS14/Reagents/Partials/explosive.yml`. Nothing else to register; `KsPartialPrototypes` finds these files before prototypes load on client, server and linter, and the packaged localisation cache uses the same rule (`KsPartialPrototypes.IsPartialFile`). Keep them next to the feature they change, holding only partials: inside one, an id that *accidentally* matches an existing prototype silently merges into it. A file that can't be moved or renamed can be listed in `KsPartialPrototypes.ListedPaths`, as an exception.

Write only the fields you change. Sequences are appended to, mappings combined key by key, plain values replaced:

```yaml
# adds a track to upstream's collection; every upstream track stays
- type: !PartialOnly soundCollection
  id: LobbyMusic
  files:
  - /Audio/_KsModule/LobbyMusic/melcom-cyberpunk.ogg
```

- **`!PartialOnly`** on the `type`: if the original doesn't exist (upstream renamed or removed it), do nothing rather than quietly create a prototype from the fragment. Use it always, unless the partial is meant to create the prototype.
- **`- !Remove X`** removes `X` from a sequence; **`key: !Remove`** removes a mapping key, **`key: !Remove 1`** only if its value is `1`; **`- !Remove type: SomeComponent`** removes a component.
- **`field: !Clear`** empties a sequence or mapping before your entries go in.
- **`- !Index:0 X`** inserts at a position (negative counts from the end, clamped); combine with `!Remove` to reorder. **`- !CombineIndex:0 key: value`** merges into the element *already at* that index.

Every example is on `IPrototypeManager.PartialDirectory` (`RobustToolbox/Robust.Shared/Prototypes/IPrototypeManager.cs`). Partials apply after every non-partial file. Prefer one to a `_KsModule_ReplacedPrototypes` replacement, which restates the whole prototype and drifts from upstream. Cover a partial with a test that the merged prototype has your change *and* upstream's data (`KsLobbyMusicPartialTest`): one that stopped applying looks exactly like the unmodified prototype.
