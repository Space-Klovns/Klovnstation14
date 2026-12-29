using Content.Server._FarHorizons.NodeContainer.Nodes;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Atmos;
using Content.Shared.IdentityManagement;
using Content.Shared.Radiation.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using System.Linq;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Radio.EntitySystems;
using Robust.Shared.Prototypes;
using Content.Shared.Radio;
using Content.Server.Chat.Systems;
using Content.Server.Station.Systems;
using Robust.Shared.Utility;
using Content.Shared.Trigger.Systems;
using Content.Shared.Station.Components;
using Robust.Shared.Audio;
using Robust.Shared.Collections;
using Robust.Shared.Random;
using Content.Shared.Database;
using Content.Server.Administration.Logs;
using Content.Server.Audio;
using Content.Shared.Throwing;
using Content.Shared._KS14.Deferral;
using Content.Shared.Atmos.Components;
using Content.Server.Radiation.Systems;

namespace Content.Server._FarHorizons.Power.Generation.FissionGenerator;

public sealed partial class NuclearReactorSystem : SharedNuclearReactorSystem
{
    // The great wall of dependencies
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private Content.Server._KS14.Fluidmos.KsFluidmosTileSystem _ksFluidmosTileSystem = default!; // KS14
    [Dependency] private EntityManager _entityManager = default!;
    [Dependency] private NodeContainerSystem _nodeContainer = default!;
    [Dependency] private NodeGroupSystem _nodeGroupSystem = default!;
    [Dependency] private ReactorPartSystem _partSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private UserInterfaceSystem _uiSystem = null!;
    [Dependency] private ExplosionSystem _explosionSystem = default!;
    [Dependency] private RadioSystem _radioSystem = default!;
    [Dependency] private ChatSystem _chatSystem = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private TriggerSystem _triggerSystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;
    [Dependency] private AmbientSoundSystem _ambientSoundSystem = default!;
    [Dependency] private ThrowingSystem _throwingSystem = default!;
    [Dependency] private RadiationSystem _radiationSystem = default!;

    private static readonly int _gridWidth = NuclearReactorComponent.ReactorGridWidth;
    private static readonly int _gridHeight = NuclearReactorComponent.ReactorGridHeight;
    private RadioChannelPrototype? _engi;

    private static readonly SoundSpecifier MeltdownSoundSpecifier = new SoundPathSpecifier("/Audio/Misc/delta_alt.ogg");

    /// <summary>
    ///     If a float on the component is this far from it's new
    ///         value on the server, then it's value won't be dirtied.
    /// </summary>
    private const float NetUpdateFloatTolerance = 1f;

    // KS14 start
    /// <summary>
    ///     The largest control rod step a client may request: the "+ +" / "- -" buttons in NuclearReactorWindow send 0.1.
    /// </summary>
    private const float MaxControlRodStep = 0.1f;
    // KS14 end

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NuclearReactorComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<NuclearReactorComponent, AtmosDeviceUpdateEvent>(OnUpdate);
        SubscribeLocalEvent<NuclearReactorComponent, AtmosDeviceDisabledEvent>(OnDisabled);

        SubscribeLocalEvent<NuclearReactorComponent, EntInsertedIntoContainerMessage>(OnPartChanged);
        SubscribeLocalEvent<NuclearReactorComponent, EntRemovedFromContainerMessage>(OnPartChanged);
        SubscribeLocalEvent<NuclearReactorComponent, ReactorItemActionMessage>(OnItemActionMessage);
        SubscribeLocalEvent<NuclearReactorComponent, ReactorControlRodModifyMessage>(OnControlRodMessage);
        SubscribeLocalEvent<NuclearReactorComponent, BoundUIOpenedEvent>(OnUIOpened);
    }

    private void OnUIOpened(Entity<NuclearReactorComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is not NuclearReactorUiKey.Key)
            return;

        UpdateStaticUI(ent.Owner, ent.Comp);
    }

    private void OnPartChanged(EntityUid uid, NuclearReactorComponent component, ContainerModifiedMessage args) => ReactorTryGetSlot(uid, "part_slot", out component.PartSlot!);

    private void OnMapInit(Entity<NuclearReactorComponent> entity, ref MapInitEvent _)
    {
        if (entity.Comp.VisualGrid[0, 0].Id == 0)
            InitGrid(entity);

        entity.Comp.ComponentGrid = new ReactorPartComponent[_gridWidth, _gridHeight];
        var prefab = SelectPrefab(entity.Comp.Prefab);
        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                entity.Comp.FluxGrid[x, y] = [];
                entity.Comp.ComponentGrid[x, y] = prefab[x, y] != null ? new ReactorPartComponent(prefab[x, y]!) : null;
            }
        }

        UpdateGridVisual(entity, entity.Comp);
    }

    private void OnDisabled(EntityUid uid, NuclearReactorComponent comp, ref AtmosDeviceDisabledEvent args)
    {
        comp.Temperature = Atmospherics.T20C;

        foreach (var RC in comp.ComponentGrid)
            if (RC != null)
                RC.Temperature = Atmospherics.T20C;

        Array.Clear(comp.ComponentGrid);
        Array.Clear(comp.VisualGrid);
        Array.Clear(comp.FluxGrid);
        comp.AirContents?.Clear();
    }

    /// <summary>
    ///     Evalutes some values on the reactor entity,
    ///         dirtying the entity if deemed necessary.
    /// </summary>
    private void ProcessReactorMainNetUpdate(
        in Entity<NuclearReactorComponent> entity,
        float newTemperature
    )
    {
        if (!MathHelper.CloseTo(newTemperature, entity.Comp.LastDirtiedTemperature, NetUpdateFloatTolerance))
        {
            entity.Comp.LastDirtiedTemperature = newTemperature;
            DirtyField(entity, entity.Comp, nameof(entity.Comp.Temperature), MetaData(entity));
        }
    }

    private void OnUpdate(Entity<NuclearReactorComponent> ent, ref AtmosDeviceUpdateEvent args)
    {
        var comp = ent.Comp;
        var uid = ent.Owner;

        ProcessCaseRadiation(ent);

        if (comp.Melted)
            return;

        if (!_nodeContainer.TryGetNodes(uid, comp.InletName, comp.OutletName, out OffsetPipeNode? inlet, out OffsetPipeNode? outlet))
            return;

        // Try to connect to a distant pipe
        // This is BAD and I HATE IT... and I'm too lazy to fix it
        if (inlet.ReachableNodes.Count == 0)
            _nodeGroupSystem.QueueReflood(inlet);
        if (outlet.ReachableNodes.Count == 0)
            _nodeGroupSystem.QueueReflood(outlet);

        _appearance.SetData(uid, ReactorVisuals.Input, inlet.Air.TotalMoles > 20);
        _appearance.SetData(uid, ReactorVisuals.Output, outlet.Air.TotalMoles > 20);

        var AirContents = new GasMixture { FluidCapable = true /* KS14: added */ };

        var TempRads = 0;

        var NeutronCount = 0;
        var MeltedComps = 0;
        var ControlRods = 0;
        var AvgControlRodInsertion = 0f;
        var TotalNRads = 0f;
        var TotalRads = 0f;
        var TotalSpent = 0f;
        var TempChange = 0f;

        var GasInput = inlet.Air.RemoveVolume(inlet.Air.Volume);

        AirContents.Volume = inlet.Air.Volume;
        GasInput.Volume = AirContents.Volume;

        // Even though it's probably bad for performace, we have to do the for x, for y loops 3 times
        // to ensure the processes do not interfere with each other

        // Rod interactions
        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                if (comp.ComponentGrid![x, y] != null)
                {
                    var reactorPartComponent = comp.ComponentGrid[x, y]!;
                    if (reactorPartComponent.Properties == null)
                        _partSystem.SetProperties(reactorPartComponent, out reactorPartComponent.Properties);

                    var gas = _partSystem.ProcessGas(reactorPartComponent!, ent, args, GasInput);
                    GasInput.Volume -= reactorPartComponent!.GasVolume;

                    if (gas != null)
                        _atmosphereSystem.Merge(AirContents, gas);

                    _partSystem.ProcessHeat(reactorPartComponent, ent, GetGridNeighbors(comp, x, y), this);
                    comp.TemperatureGrid[x, y] = reactorPartComponent.Temperature;

                    if (reactorPartComponent.RodType == (byte)ReactorPartComponent.RodTypes.Control)
                    {
                        AvgControlRodInsertion += reactorPartComponent.NeutronCrossSection;
                        reactorPartComponent.ConfiguredInsertionLevel = comp.ControlRodInsertion;
                        ControlRods++;
                    }

                    if (reactorPartComponent.Melted)
                        MeltedComps++;

                    comp.FluxGrid[x, y] = _partSystem.ProcessNeutrons(reactorPartComponent, comp.FluxGrid[x, y], uid, out var deltaT);
                    TempChange += deltaT;

                    TotalNRads += reactorPartComponent.Properties.NeutronRadioactivity;
                    TotalRads += reactorPartComponent.Properties.Radioactivity;
                    TotalSpent += reactorPartComponent.Properties.FissileIsotopes;
                }
                else
                    comp.TemperatureGrid[x, y] = 0;
            }
        }

        // Snapshot of the flux grid that won't get messed up by the neutron calculations
        var flux = new ValueList<ReactorNeutron>[_gridWidth, _gridHeight];
        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                flux[x, y] = new ValueList<ReactorNeutron>(comp.FluxGrid[x, y]);
                comp.NeutronGrid[x, y] = comp.FluxGrid[x, y].Count;
            }
        }

        // Move neutrons
        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                foreach (var neutron in flux[x, y])
                {
                    NeutronCount++;

                    var dir = neutron.dir.AsFlag();
                    // Bit abuse
                    var xmod = (((byte)dir >> 1) % 2) - (((byte)dir >> 3) % 2);
                    var ymod = (((byte)dir >> 2) % 2) - ((byte)dir % 2);

                    if (x + xmod >= 0 && y + ymod >= 0 && x + xmod <= _gridWidth - 1
                        && y + ymod <= _gridHeight - 1)
                    {
                        comp.FluxGrid[x + xmod, y + ymod].Add(neutron);
                        comp.FluxGrid[x, y].Remove(neutron);
                    }
                    else
                    {
                        comp.FluxGrid[x, y].Remove(neutron);
                        TempRads++; // neutrons hitting the casing get blasted in to the room - have fun with that engineers!
                    }
                }
            }
        }

        var CasingGas = ProcessCasingGas(comp, args, GasInput);
        if (CasingGas != null)
            _atmosphereSystem.Merge(AirContents, CasingGas);

        // If there's still input gas left over
        _atmosphereSystem.Merge(AirContents, GasInput);

        // TODO: probably more for this
        if (GameTiming.CurTime >= ent.Comp.NextIndicatorUpdateBy)
        {
            GetOverallStateChange(ent, out var isNowSmoking, out var isNowBurning);
            UpdateTempIndicators(ent, isNowSmoking, isNowBurning);
        }

        ProcessReactorMainNetUpdate(
            ent,
            ent.Comp.Temperature
        );

        comp.RadiationLevel = Math.Clamp(comp.RadiationLevel + TempRads, 0, 50);

        comp.NeutronCount = NeutronCount;
        comp.MeltedParts = MeltedComps;
        comp.DetectedControlRods = ControlRods;
        comp.AvgInsertion = AvgControlRodInsertion / ControlRods;
        comp.TotalNRads = TotalNRads;
        comp.TotalRads = TotalRads;
        comp.TotalSpent = TotalSpent;

        // Averaging my averages
        for (var i = 1; i < comp.ThermalPowerL1.Length; i++)
        {
            comp.ThermalPowerL1[i - 1] = comp.ThermalPowerL1[i];
        }
        comp.ThermalPowerL1[^1] = TempChange;
        for (var i = 1; i < comp.ThermalPowerL2.Length; i++)
        {
            comp.ThermalPowerL2[i - 1] = comp.ThermalPowerL2[i];
        }
        comp.ThermalPowerL2[^1] = comp.ThermalPowerL1.Average();
        comp.ThermalPower = comp.ThermalPowerL2.Average();

        if (comp.Temperature > comp.ReactorMeltdownTemp) // Disabled the explode if over 1000 rads thing, hope the server survives
        {
            CatastrophicOverload(ent);
        }

        KsReturnWhatDoesNotFit(inlet.Air, outlet.Air, AirContents); // KS14: added, liquid must not pack the outlet solid
        _atmosphereSystem.Merge(outlet.Air, AirContents);

        UpdateVisuals(ent);
    }

    private void CatastrophicOverload(Entity<NuclearReactorComponent> ent)
    {
        var comp = ent.Comp;
        var uid = ent.Owner;

        var stationUid = _station.GetStationInMap(Transform(uid).MapID);
        var announcement = Loc.GetString("reactor-meltdown-announcement");
        var sender = Loc.GetString("reactor-meltdown-announcement-sender");
        _chatSystem.DispatchStationAnnouncement(stationUid ?? uid, announcement, sender, false, null, Color.Orange);

        comp.Melted = true;
        var MeltdownBadness = 0f;
        comp.AirContents ??= new() { FluidCapable = true /* KS14: added */ };

        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                if (comp.ComponentGrid[x, y] != null)
                {
                    var RC = comp.ComponentGrid[x, y];
                    if (RC == null)
                        return;
                    MeltdownBadness += ((RC.Properties!.Radioactivity * 2) + (RC.Properties.NeutronRadioactivity * 5) + (RC.Properties.FissileIsotopes * 10)) * (RC.Melted ? 2 : 1);
                    if (RC.RodType == (byte)ReactorPartComponent.RodTypes.GasChannel)
                        _atmosphereSystem.Merge(comp.AirContents, RC.AirContents ?? new());
                }
            }
        }

        // Set radiation
        comp.RadiationLevel = Math.Clamp(comp.RadiationLevel + MeltdownBadness, 0, 200);
        ProcessCaseRadiation(ent);

        comp.AirContents.AdjustMoles(Gas.Tritium, MeltdownBadness * 15);
        comp.AirContents.Temperature = Math.Max(comp.Temperature, comp.AirContents.Temperature);

        var T = _atmosphereSystem.GetTileMixture(ent.Owner, excite: true);
        _ksFluidmosTileSystem.ReleaseToTile(ent, comp.AirContents); // KS14: puddles need no tile air
        if (T != null)
        {
            _atmosphereSystem.Merge(T, comp.AirContents);
        }

        _adminLog.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(ent):reactor} catastrophically overloads, meltdown badness: {MeltdownBadness}");

        // You did not see graphite on the roof. You're in shock. Report to medical.
        for (var i = 0; i < _random.Next(10, 30); i++)
        {
            var chunk = SpawnAtPosition("NuclearDebrisChunk", new(uid, _random.NextVector2(4)));
            SynchronousDeferralSystem.Defer(() => _throwingSystem.TryThrow(chunk, _random.NextAngle().ToWorldVec(), baseThrowSpeed: 50, animated: false, playSound: false, doSpin: false));
        }

        AudioSystem.PlayPvs(new SoundPathSpecifier("/Audio/Effects/metal_break5.ogg"), uid);

        // TODO: shrapnel
        _explosionSystem.TriggerExplosive(ent.Owner, explosive: null, delete: false, totalIntensity: Math.Max(100, MeltdownBadness * 5));

        // Reset grids
        Array.Clear(comp.ComponentGrid);
        Array.Clear(comp.NeutronGrid);
        Array.Clear(comp.TemperatureGrid);
        Array.Clear(comp.FluxGrid);

        UpdateGridVisual(ent.Owner, comp);
        UpdateVisuals(ent);

        TryQueueDelRef(ref comp.WarningAlertSoundUid);
        TryQueueDelRef(ref comp.DangerAlertSoundUid);

        _ambientSoundSystem.SetAmbience(ent.Owner, false);

        if (TryComp<StationDataComponent>(stationUid, out var stationDataComponent))
            AudioSystem.PlayGlobal(MeltdownSoundSpecifier, _station.GetInStation(stationDataComponent), true, AudioParams.Default.WithVolume(-2f));

        _triggerSystem.Trigger(ent.Owner, user: null, key: ent.Comp.MeltdownKeyOut);

        // Cleanup, we need not do any further processing
        RemCompDeferred(ent, ent.Comp);

        // Actually after we're done the player can still open the reactor UI because the UI component is still there
        // I dont really care about that though
    }

    protected override void SendEngiRadio(Entity<NuclearReactorComponent> ent, string message)
    {
        _engi ??= ProtoMan.Index<RadioChannelPrototype>(ent.Comp.AlertChannel);

        _radioSystem.SendRadioMessage(ent.Owner, message, _engi, ent);
    }

    private static ValueList<ReactorPartComponent?> GetGridNeighbors(NuclearReactorComponent reactor, int x, int y)
    {
        var neighbors = new ValueList<ReactorPartComponent?>();
        if (x - 1 < 0)
            neighbors.Add(null);
        else
            neighbors.Add(reactor.ComponentGrid[x - 1, y]);
        if (x + 1 >= _gridWidth)
            neighbors.Add(null);
        else
            neighbors.Add(reactor.ComponentGrid[x + 1, y]);
        if (y - 1 < 0)
            neighbors.Add(null);
        else
            neighbors.Add(reactor.ComponentGrid[x, y - 1]);
        if (y + 1 >= _gridHeight)
            neighbors.Add(null);
        else
            neighbors.Add(reactor.ComponentGrid[x, y + 1]);
        return neighbors;
    }

    private GasMixture? ProcessCasingGas(NuclearReactorComponent reactor, AtmosDeviceUpdateEvent args, GasMixture inGas)
    {
        GasMixture? ProcessedGas = null;
        if (reactor.AirContents != null)
        {
            var DeltaT = reactor.Temperature - reactor.AirContents.Temperature;
            var DeltaTr = Math.Pow(reactor.Temperature, 4) - Math.Pow(reactor.AirContents.Temperature, 4);

            var k = (Math.Pow(10, 6 / 5) - 1) / 2;
            var A = 1 * (0.4 * 8);

            var ThermalEnergy = _atmosphereSystem.GetThermalEnergy(reactor.AirContents);

            var COECheck = ThermalEnergy + reactor.Temperature * reactor.ThermalMass;

            var Hottest = Math.Max(reactor.AirContents.Temperature, reactor.Temperature);
            var Coldest = Math.Min(reactor.AirContents.Temperature, reactor.Temperature);

            var MaxDeltaE = Math.Clamp((k * A * DeltaT) + (5.67037442e-8 * A * DeltaTr),
                (reactor.Temperature * reactor.ThermalMass) - (Hottest * reactor.ThermalMass),
                (reactor.Temperature * reactor.ThermalMass) - (Coldest * reactor.ThermalMass));

            reactor.AirContents.Temperature = (float)Math.Clamp(reactor.AirContents.Temperature +
                (MaxDeltaE / _atmosphereSystem.GetHeatCapacity(reactor.AirContents, true)), Coldest, Hottest);

            reactor.Temperature = (float)Math.Clamp(reactor.Temperature -
                ((_atmosphereSystem.GetThermalEnergy(reactor.AirContents) - ThermalEnergy) / reactor.ThermalMass), Coldest, Hottest);

            var COEVerify = _atmosphereSystem.GetThermalEnergy(reactor.AirContents) + reactor.Temperature * reactor.ThermalMass;

            // not sure why the first debugthrow is commented out
            //DebugTools.Assert(MathF.Abs(COEVerify - COECheck) <= 64, $"Reactor COE violation, difference of {MathF.Abs(COEVerify - COECheck)}");
            DebugTools.Assert(reactor.AirContents.Temperature > 0 && reactor.Temperature > 0, "Reactor casing temperature calculation resulted in sub-zero value.");

            ProcessedGas = reactor.AirContents;
        }

        if (inGas != null && _atmosphereSystem.GetThermalEnergy(inGas) > 0)
        {
            reactor.AirContents = inGas.RemoveVolume(Math.Min(reactor.ReactorVesselGasVolume * _atmosphereSystem.PumpSpeedup() * args.dt, inGas.Volume));

            if (reactor.AirContents != null && reactor.AirContents.TransferMoles /* KS14: TotalMoles -> TransferMoles, liquid coolant is worth holding on to */ < 1)
            {
                if (ProcessedGas != null)
                {
                    _atmosphereSystem.Merge(ProcessedGas, reactor.AirContents);
                    reactor.AirContents.Clear();
                }
                else
                {
                    ProcessedGas = reactor.AirContents;
                    reactor.AirContents = null; // KS14: AirContents.Clear() -> null, which cleared what was just handed over
                }
            }
        }
        return ProcessedGas;
    }

    private void ProcessCaseRadiation(Entity<NuclearReactorComponent> ent)
    {
        var comp = EnsureComp<RadiationSourceComponent>(ent.Owner);

        _radiationSystem.SetIntensity((ent.Owner, comp), ent.Comp.RadiationLevel);
        ent.Comp.RadiationLevel /= 2;
    }

    private static ReactorPartComponent?[,] SelectPrefab(string? select) => select switch
    {
        "normal" => NuclearReactorPrefabs.Normal,
        "debug" => NuclearReactorPrefabs.Debug,
        "meltdown" => NuclearReactorPrefabs.Meltdown,
        "alignment" => NuclearReactorPrefabs.Alignment,
        _ => NuclearReactorPrefabs.Empty,
    };

    private void InitGrid(Entity<NuclearReactorComponent> ent)
    {
        var xspace = 18f / 32f;
        var yspace = 15f / 32f;

        var yoff = 5f / 32f;

        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                // ...48 entities stuck on the grid, spawn one more, pass it around, 49 entities stuck on the grid...
                ent.Comp.VisualGrid[x, y] = _entityManager.GetNetEntity(SpawnAttachedTo("ReactorComponent", new(ent.Owner, xspace * (y - 3), (-yspace * (x - 3)) - yoff)));
            }
        }
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<NuclearReactorComponent>();

        while (query.MoveNext(out var uid, out var reactor))
        {
            UpdateUI(uid, reactor);
        }
    }

    private void UpdateUI(EntityUid uid, NuclearReactorComponent reactor)
    {
        if (!_uiSystem.IsUiOpen(uid, NuclearReactorUiKey.Key))
            return;

        var zoff = _gridWidth * _gridHeight;

        var temp = new float[_gridWidth * _gridHeight];
        var neutron = new int[_gridWidth * _gridHeight];
        var partInfo = new float[_gridWidth * _gridHeight * 3];

        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                var reactorPart = reactor.ComponentGrid[x, y];

                if (reactorPart != null && reactorPart.Properties == null)
                    _partSystem.SetProperties(reactorPart, out reactorPart.Properties);

                var pos = (x * _gridWidth) + y;
                temp[pos] = (float)reactor.TemperatureGrid[x, y];
                neutron[pos] = reactor.NeutronGrid[x, y];

                partInfo[pos] = reactorPart != null ? (float)reactorPart.Properties!.NeutronRadioactivity : 0;
                partInfo[pos + zoff] = reactorPart != null ? (float)reactorPart.Properties!.Radioactivity : 0;
                partInfo[pos + (zoff * 2)] = reactorPart != null ? (float)reactorPart.Properties!.FissileIsotopes : 0;
            }
        }

        _uiSystem.SetUiState(uid, NuclearReactorUiKey.Key,
           new NuclearReactorBuiState
           {
               TemperatureGrid = temp,
               NeutronGrid = neutron,
               PartInfo = partInfo,
               ItemName = reactor.PartSlot.Item != null ? Identity.Name((EntityUid)reactor.PartSlot.Item, _entityManager) : null,

               ReactorTemp = reactor.Temperature,
               ReactorRads = reactor.RadiationLevel,
               ReactorTherm = reactor.ThermalPower,

               ControlRodActual = reactor.AvgInsertion,
               ControlRodSet = reactor.ControlRodInsertion,
           });
    }

    private void UpdateStaticUI(EntityUid uid, NuclearReactorComponent reactor)
    {
        if (!_uiSystem.IsUiOpen(uid, NuclearReactorUiKey.Key))
            return;

        var icon = new string[_gridWidth * _gridHeight];
        var partName = new string[_gridWidth * _gridHeight];

        for (var x = 0; x < _gridWidth; x++)
        {
            for (var y = 0; y < _gridHeight; y++)
            {
                var reactorPart = reactor.ComponentGrid[x, y];
                var pos = (x * _gridWidth) + y;
                icon[pos] = reactorPart != null ? reactorPart.IconStateInserted : "base";
                partName[pos] = reactorPart != null ? ProtoMan.Index(reactorPart.ProtoId).Name : "empty";
            }
        }

        _uiSystem.ServerSendUiMessage(uid, NuclearReactorUiKey.Key,
            new NuclearReactorStaticDataMessage
            {
                IconGrid = icon,
                PartName = partName,
            });
    }

    private void OnItemActionMessage(Entity<NuclearReactorComponent> ent, ref ReactorItemActionMessage args)
    {
        var comp = ent.Comp;
        var pos = args.Position;

        // KS14 start: the position is client-sent, so it must be inside the grid (checked on the doubles, before the int cast)
        if (pos.X < 0 || pos.Y < 0
            || pos.X >= comp.ComponentGrid.GetLength(0) || pos.Y >= comp.ComponentGrid.GetLength(1))
            return;
        // KS14 end

        var part = comp.ComponentGrid[(int)pos.X, (int)pos.Y];

        if (comp.PartSlot.Item == null == (part == null))
            return;

        if (comp.PartSlot.Item == null)
        {
            if (part!.Melted) // No removing a part if it's melted
            {
                AudioSystem.PlayPvs(new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg"), ent.Owner);
                return;
            }

            var item = SpawnInContainerOrDrop(part!.ProtoId, ent.Owner, "part_slot");
            _entityManager.RemoveComponent<ReactorPartComponent>(item);
            _entityManager.AddComponent(item, new ReactorPartComponent(part!));

            _adminLog.Add(LogType.Action, $"{ToPrettyString(args.Actor):actor} removed {ToPrettyString(item):item} from position {args.Position} in {ToPrettyString(ent):target}");
            comp.ComponentGrid[(int)pos.X, (int)pos.Y] = null;
        }
        else
        {
            if (TryComp(comp.PartSlot.Item, out ReactorPartComponent? reactorPart))
                comp.ComponentGrid[(int)pos.X, (int)pos.Y] = new ReactorPartComponent(reactorPart);
            else
                return;

            _adminLog.Add(LogType.Action, $"{ToPrettyString(args.Actor):actor} added {ToPrettyString(comp.PartSlot.Item):item} to position {args.Position} in {ToPrettyString(ent):target}");
            var proto = _entityManager.GetComponent<MetaDataComponent>(comp.PartSlot.Item.Value).EntityPrototype;
            comp.ComponentGrid[(int)pos.X, (int)pos.Y]!.ProtoId = proto != null ? proto.ID : "BaseReactorPart";
            _entityManager.DeleteEntity(comp.PartSlot.Item);
        }

        UpdateGridVisual(ent, comp);
        UpdateStaticUI(ent.Owner, comp);
        UpdateUI(ent.Owner, comp);
    }

    private void OnControlRodMessage(Entity<NuclearReactorComponent> ent, ref ReactorControlRodModifyMessage args)
    {
        // KS14 start: the change is client-sent (infinity survives deserialisation), so cap it to the biggest step the UI offers
        var change = Math.Clamp(args.Change, -MaxControlRodStep, MaxControlRodStep);
        KsSetControlRodInsertion(ent, ent.Comp.ControlRodInsertion + change);

        _adminLog.Add(LogType.AtmosVolumeChanged, LogImpact.Medium,
            $"{ToPrettyString(args.Actor):actor} changed the control rod insertion of {ToPrettyString(ent):target} by {change} to {ent.Comp.ControlRodInsertion}");
        // KS14 end
    }

    private void UpdateVisuals(Entity<NuclearReactorComponent> ent)
    {
        var comp = ent.Comp;
        var uid = ent.Owner;

        _appearance.SetData(uid, ReactorVisuals.Sprite, comp.Melted ? Reactors.Melted : Reactors.Normal);
        if (comp.Melted)
        {
            _appearance.SetData(uid, ReactorVisuals.Lights, ReactorWarningLights.LightsOff);
            _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Off);
            return;
        }

        // Temperature & radiation warning
        if (comp.Temperature >= comp.ReactorOverheatTemp || comp.RadiationLevel > 15)
            if (comp.Temperature >= comp.ReactorFireTemp || comp.RadiationLevel > 30)
                _appearance.SetData(uid, ReactorVisuals.Lights, ReactorWarningLights.LightsMeltdown);
            else
                _appearance.SetData(uid, ReactorVisuals.Lights, ReactorWarningLights.LightsWarning);
        else
            _appearance.SetData(uid, ReactorVisuals.Lights, ReactorWarningLights.LightsOff);

        _ambientSoundSystem.SetAmbience(ent.Owner, comp.Temperature > Atmospherics.T20C);

        // Status screen / side lights
        switch (comp.Temperature)
        {
            case float n when n is <= Atmospherics.T20C:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Off);
                break;
            case float n when n > Atmospherics.T20C && n <= comp.ReactorOverheatTemp:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Active);
                break;
            case float n when n > comp.ReactorOverheatTemp && n <= comp.ReactorFireTemp:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Overheat);
                break;
            case float n when n > comp.ReactorFireTemp && n <= comp.ReactorMeltdownTemp:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Meltdown);
                break;
            case float n when n > comp.ReactorMeltdownTemp && n <= float.PositiveInfinity:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Boom);
                break;
            default:
                _appearance.SetData(uid, ReactorVisuals.Status, ReactorStatusLights.Off);
                break;
        }
    }
}
