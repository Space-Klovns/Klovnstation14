# Plumbing: layered ducts, liquid pumps and manifolds

This document explains how the plumbing rework fits together for maintainers: what each part owns, why it is shaped
that way, and what is still open. Player-facing behaviour is described by the guidebook pages under
`Resources/ServerInfo/_StarLight/Guidebook/Engineering/Plumbing*.xml` (English) and their Russian mirrors under
`Resources/ServerInfo/_KS14/Guidebook/ru-RU/`.

## What changed

- **Sprites** come from tgstation pinned to `0797cd8b58f862b195b5843c502d5bfcae3742df`
  (`icons/obj/pipes_n_cables/hydrochem/plumbers.dmi` and `fluid_ducts.dmi`), converted under
  `Resources/Textures/_KS14/Structures/Piping/Plumbing/`. The missing `filterF`, `pill_press_off`,
  `ductConnector` and `ductConnector_connected` states are derived from TG pixels and documented in the RSI metadata.
  The old Starlight plumbing RSIs are gone.
- **Plumbing prototypes** live under `Resources/Prototypes/_KS14/Entities/Structures/Piping/Plumbing/` so fork-owned
  changes need no divergence markers.
- **Three pipe layers** (Primary, Secondary, Tertiary) apply to ducts and machines. Variants are generated with
  `!type:CreateVariants` like upstream PR 44507, and the RPLD picks a layer with the same mode controls as the RPD.
- **Liquid pumps** replace direct pipe connectivity on geysers: a pump sits on a whitelisted liquid source, fills its
  own buffer, and offers that buffer to the plumbing network as an outlet.
- **Fluid duct manifolds** connect all three layers of a duct run together, like the gas pipe manifold connects pipe
  layers.

## How it works

### Layers

- `PlumbingNode.CurrentPipeLayer` mirrors `PipeNode.CurrentPipeLayer`; `GetReachableNodes` only links nodes on the
  same layer.
- Plumbing variants set `AtmosPipeLayers.pipeLayer` (0/1/2) and `pipeLayersLocked: true`. Because locked entities
  return early from `SharedAtmosPipeLayersSystem.SetPipeLayer`, the server `AtmosPipeLayersSystem` syncs
  `PlumbingNode` layers from the initial component layer on `ComponentInit`. This must stay separate from `PipeNode`
  sync so `GasPipeManifold`'s explicit per-node layers are not overwritten.
- Duct variants vary `Sprite.drawdepth` (`ThinPipe`/`ThinPipeAlt1`/`ThinPipeAlt2`) and `Sprite.offset`
  (`±0.15625` diagonal); machine variants vary a smaller `Sprite.offset` (`±0.0625`). Duct offsets are large enough
  to read clearly on the floor.
- `AlignRPDAtmosPipeLayers` copies the selected variant's `SpriteComponent.Offset` onto the placement overlay after
  rebuilding its texture list, so the RPLD ghost shows the layer offset. In Free mode the client sends its eye
  rotation until the server's networked `LastKnownEyeRotation` confirms it, so a new RPD or a dropped early event
  still places on the layer shown by the ghost.
- RPLD layer placement is gated on `IsRpd || IsRPLD` in `RCDSystem`, `AlignRPDAtmosPipeLayers` and
  `RCDConstructionGhostSystem`; plain RCDs get no layer UI. The layer variant is resolved through
  `IPrototypeManager.TryGetVariantCollection` in both client ghost and server spawn. The selected layer travels
  with the `RCDDoAfterEvent`, so delayed operations keep their own layer.
- RPD and RPLD placement validates pipe/duct entities by node direction, layer and network kind instead of whole
  entity identity: perpendicular pipes or ducts can share a tile, and pipes on different layers do not block each
  other. The RPD replaces an overlapping deconstructable pipe; the RPLD refuses an overlapping duct.
- `RotatableSystem.Flip` preserves the source entity's current pipe layer when replacing a flippable layered device
  with its mirror prototype.

### Liquid pump sources

- `KsLiquidPumpSourceComponent` marks a pumpable source and names its solution (`solution` on geysers).
- `KsLiquidPumpComponent.SourceWhitelist` is an `EntityWhitelist`; its prototype lists
  `components: [ KsLiquidPumpSource ]`. Placement validity (`RCDSystem`), anchor attempts and server binding all use
  that whitelist with `EntityWhitelistSystem` instead of hardcoding geysers.
- A source is only eligible while anchored. One pump may occupy a source tile: RPLD placement and wrench anchoring
  both reject a second pump.
- The pump stays grid-anchored and tracks its source in `SourceUid` rather than reparenting its transform. The engine's
  Transform state handling rejects an anchored transform parented to a non-grid entity (Debug assertions), so this
  binding gives the same lifecycle behaviour without tripping engine invariants: unanchoring or deleting the source
  clears the binding and unanchors the pump; re-anchoring rebinds it.
- `KsLiquidPumpSystem` moves `TransferRate * dt` units (100 u/s by default, 200 u buffer) from the source solution to
  the pump buffer with `SplitSolution`/`TryAddSolution`, preserving temperature and reagent data. `PlumbingVisuals.Running`
  drives `pump-on` only while reagent actually moves.
- `SourceOffset` is an optional upward sprite offset applied only while anchored on a source. It defaults to zero;
  `LayerOffset` holds the per-layer offset. `KsLiquidPumpVisualsSystem` applies both on the client from
  `KsLiquidPumpVisuals.OnSource`.
- Geysers keep their solution, regeneration, examining and solution visuals, but no longer carry plumbing devices,
  outlets or nodes.

### Fluid duct manifold

- `PlumbingDuctManifold` carries six `PlumbingNode`s: north and south on layers 0, 1 and 2. It inherits the common
  duct components from `PlumbingDuctSansLayers` but deliberately has no `AtmosPipeLayers`, so its nodes keep their
  explicit layer values.
- `KsFluidDuctManifoldSystem` wires every inlet node to every outlet node with `PlumbingNode.AddAlwaysReachable` on
  component init, matching `GasPipeManifoldSystem`. `InletNames` and `OutletNames` are data fields.
- It is placed from the RPLD's duct category and is not layer-locked or variantized because it spans all layers.

## Tests and open items

- `KsAtmosPipeLayerVariantTests`, `KsRpdPipeLayerTests`, `KsRpdPipeLayerPlacementTests`: variant collections,
  construction recipe targets and RPD layer placement for atmospheric devices.
- `PlumbingCreateVariantsIntegrityTest`, `PlumbingLayerSeparationTest`, `RpldLayerPlacementTest`,
  `PlumbingSpriteReferenceTest`, `KsRpldPipeLayerTests`: plumbing variant/layer contract, network separation, RPLD
  placement and sprite references.
- `KsLiquidPumpTests`, `KsLiquidPumpContentTests`: placement/anchor prediction, source binding lifecycle, buffer/rate
  transfer and content guards.
- `KsFluidDuctManifoldTest`: all manifold layers share one network and connect adjacent ducts.

Open items: in-game visual verification of duct rotation and derived connector/filter sprites, layer offset
readability and RPLD ghost appearance has not been captured as media yet. RPLD machine placement still refuses two
machines on one tile even on different layers, matching the existing plumbing-machine occupancy rule.
