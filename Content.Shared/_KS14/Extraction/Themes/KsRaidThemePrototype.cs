using Content.Shared.Atmos;
using Content.Shared.Procedural;
using Content.Shared._KS14.Extraction.Themes.Exits;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Extraction.Themes.Security;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;

namespace Content.Shared._KS14.Extraction.Themes;

/// <summary>
///     What one raid is made of: the dungeon it is generated from, how it is lit and aired, where players are put in
///         and taken out, and what stands in each zone by distance from the insertion points. A kind of its own so
///         the client knows it, as every prototype kind must exist on both sides. Inheriting: themes with fields in common share an
///         abstract parent and set only what differs. A child that sets <see cref="Zones"/> replaces the parent's list.
/// </summary>
[Prototype]
public sealed partial class KsRaidThemePrototype : IPrototype, IInheritingPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [ParentDataField(typeof(AbstractPrototypeIdArraySerializer<KsRaidThemePrototype>))]
    public string[]? Parents { get; private set; }

    [NeverPushInheritance]
    [AbstractDataField]
    public bool Abstract { get; private set; }

    [DataField(required: true)]
    public ProtoId<DungeonConfigPrototype> Dungeon;

    /// <summary>
    ///     Room pack presets to build this raid from, in place of those its <see cref="Dungeon"/> config's
    ///         <c>PrefabDunGen</c> lists; how big the raid is. Null: the config's own.
    /// </summary>
    [DataField]
    public List<ProtoId<DungeonPresetPrototype>>? Presets;

    /// <summary>
    ///     A raid map without a structural core (<c>KsCoreDunGen</c>), or whose core cannot be walked into through a
    ///         connector room, is generated again.
    /// </summary>
    [DataField]
    public bool RequireCore;

    /// <summary>
    ///     Whether extraction points may stand in the core and its connector rooms. Off, whatever is taken from the
    ///         core has to be carried back out.
    /// </summary>
    [DataField]
    public bool AllowCoreExtraction;

    [DataField]
    public Color AmbientLight = Color.FromHex("#4a4f63");

    /// <summary>
    ///     The light under the facility's roof: what every tile of the raid grid is lit by before any lamp, as the map's
    ///         <see cref="AmbientLight"/> reaches only what is open to space. Drawn over the ambient by its alpha (opaque
    ///         replaces it), and read the same way by the NPCs' sight. 10% grey at 163/255 alpha by default: over the
    ///         raid's black ambient, about 6.4% light. Dim, and below what the raid NPCs' sight asks for (their
    ///         minimumLightLevel), unless they have night vision.
    /// </summary>
    [DataField]
    public Color RoofLight = new(0.10f, 0.10f, 0.10f, 163f / 255f);

    /// <summary>
    ///     The air is the standard oxygen and nitrogen mixture at this temperature.
    /// </summary>
    [DataField]
    public float Temperature = Atmospherics.T20C;

    /// <summary>
    ///     Client parallax id (<c>ParallaxComponent</c> holds a string, as parallax is client-dependent; the prototype
    ///         type is client-only, so a <c>ProtoId</c> is not possible here). The default is the public building block.
    /// </summary>
    [DataField]
    public string Parallax = "KsRawBluespace";

    [DataField]
    public int InsertionCount = 2;

    /// <summary>
    ///     Deploy points beside the <see cref="InsertionCount"/> insertions, picked after the layout from a stream of
    ///         their own, so the layout and all that follows from it are the same with or without them. Same rooms as
    ///         the insertions, never a shorter walk to the core than the nearest insertion's, at least
    ///         <see cref="MinExtractionDistance"/> from the extraction points, spread out from the insertions and
    ///         each other; fewer where too few tiles qualify. 0: none.
    /// </summary>
    [DataField]
    public int ExtraInsertionCount;

    /// <summary>
    ///     A deploy point any living mob within this many tiles has a clear line to is picked only when every point is.
    /// </summary>
    [DataField]
    public float DeploySightRange = 20f;

    [DataField]
    public int ExtractionCount = 2;

    /// <summary>
    ///     Which of the <see cref="ExtractionCount"/> extraction points are conditional kinds (an escape pod bay, a crate
    ///         pad, a toll gate) instead of the rule's plain one. Null: all plain.
    /// </summary>
    [DataField]
    public KsRaidExitMix? Exits;

    /// <summary>
    ///     Steps by foot from the nearest insertion that an extraction point must be at least, and from the
    ///         nearest extraction point that an extra insertion must be.
    /// </summary>
    [DataField]
    public int MinExtractionDistance = 40;

    [DataField]
    public int MinReachableRooms = 6;

    /// <summary>
    ///     On a sectored map: an insertion tile's walk to the nearest connector room's inner door is at least this many
    ///         times its straight distance to the core's square, so no way in leads straight to the core. 0: off.
    /// </summary>
    [DataField]
    public float MinCoreWalkRatio;

    /// <summary>
    ///     Seeds <c>seed</c>, <c>seed + 1</c>, ... are tried this many times before generation gives up. Generous, as a
    ///         further attempt only costs time when the last was discarded, and giving up costs the whole raid.
    /// </summary>
    [DataField]
    public int GenerationAttempts = 8;

    /// <summary>
    ///     No NPC stands on a tile this many steps or fewer from an insertion.
    /// </summary>
    [DataField]
    public int NpcSafeDistance = 12;

    /// <summary>
    ///     The most NPCs one raid map is populated with, whatever the zones' budgets add up to. Rooms are filled in
    ///         random order, so a cap that is reached leaves some rooms empty, not a whole zone.
    /// </summary>
    [DataField]
    public int MaxNpcs = 60;

    /// <summary>
    ///     Distance zones (no <see cref="KsRaidZone.Ring"/> set): from the insertions inwards, ascending by
    ///         <see cref="KsRaidZone.MaxDistanceFraction"/>; the last catches the rest. Every raid has at least one
    ///         room in each, so a layout with fewer reachable rooms than zones is retried. With a structural core the
    ///         deepest zone is exactly the core's rooms and the one before it holds its connector rooms, besides the
    ///         outer rooms that fall in it.
    ///     Ring zones (<see cref="KsRaidZone.Ring"/> set on every one), for a sectored map: the
    ///         <see cref="KsRaidRing.Outer"/> zones are the kinds a sector can be, one drawn for each sector; then
    ///         exactly one <see cref="KsRaidRing.Belt"/> zone and one <see cref="KsRaidRing.Core"/> zone, the core's
    ///         last. A kind may be in no sector of a raid, so its zone has no room.
    /// </summary>
    [DataField(required: true)]
    public List<KsRaidZone> Zones = new();

    /// <summary>
    ///     What the doors of the gate rooms and of the connector rooms are swapped for,
    ///         whatever zone they are in. Null: the zone's <see cref="KsRaidZone.Airlock"/>, if it has one.
    /// </summary>
    [DataField]
    public EntProtoId? GateAirlock;

    [DataField]
    public KsRaidDecoherenceSettings Decoherence = new();

    /// <summary>
    ///     The facility's power: a generator room in the core feeding the zones marked <see cref="KsRaidZone.Powered"/>
    ///         over the containment bus. Null: no power plant, and nothing on the map is touched.
    /// </summary>
    [DataField]
    public KsRaidPowerSettings? Power;

    /// <summary>
    ///     What guards the connector rooms, the only ways into the core, at their outer doors. Null: nothing does.
    /// </summary>
    [DataField]
    public KsRaidConnectorSecurity? ConnectorSecurity;

    /// <summary>
    ///     Where the turrets of every zone with <see cref="KsRaidZone.Turrets"/> are worked from. Null: turret zones get no
    ///         control room (a data bug, logged once at generation).
    /// </summary>
    [DataField]
    public KsRaidTurretControl? TurretControl;

    /// <summary>
    ///     Rooms placed exactly once each in a raid whose condition holds. The condition is decided before the
    ///         dungeon; a raid whose dungeon could not place or join one is generated again from the next seed, and the
    ///         last attempt goes on without it. Empty: no room is asked for, and the layout draws as it always has.
    /// </summary>
    [DataField]
    public List<KsRaidSpecialRoom> SpecialRooms = new();

    /// <summary>
    ///     Whether the theme's zones are ring zones (<see cref="KsRaidZone.Ring"/>), for a sectored map.
    /// </summary>
    public bool HasRingZones()
    {
        return Zones.Count > 0 && Zones.TrueForAll(zone => zone.Ring != null);
    }

    /// <summary>
    ///     What is wrong with a theme's ring zones, if anything: rings on some zones and not others; not exactly one
    ///         belt zone and one core zone, the core's last; no outer zone; more sectors asked for than
    ///         <paramref name="sectorCount"/>, the number a map has.
    /// </summary>
    public string? GetRingZonesProblem(int sectorCount)
    {
        var ringed = Zones.FindAll(zone => zone.Ring != null).Count;
        if (ringed == 0)
            return null;

        if (ringed != Zones.Count)
            return $"theme {ID} sets a ring on {ringed} of its {Zones.Count} zones, not on all or none";

        var outer = Zones.FindAll(zone => zone.Ring == KsRaidRing.Outer);
        if (outer.Count == 0)
            return $"theme {ID} has no outer ring zone";

        if (Zones.FindAll(zone => zone.Ring == KsRaidRing.Belt).Count != 1)
            return $"theme {ID} has not exactly one belt zone";

        if (Zones.FindAll(zone => zone.Ring == KsRaidRing.Core).Count != 1 || Zones[^1].Ring != KsRaidRing.Core)
            return $"theme {ID} has not exactly one core zone, last";

        var leastSectors = 0;
        var mostSectors = 0;
        foreach (var zone in outer)
        {
            if (zone.MinSectors > zone.MaxSectors)
                return $"theme {ID} has an outer zone of at least {zone.MinSectors} sectors and at most {zone.MaxSectors}";

            leastSectors += zone.MinSectors;
            mostSectors += zone.SectorWeight > 0f ? zone.MaxSectors : zone.MinSectors;
        }

        if (leastSectors > sectorCount || mostSectors < sectorCount)
            return $"theme {ID}'s outer zones take {leastSectors} to {mostSectors} sectors, not {sectorCount}";

        return null;
    }
}
