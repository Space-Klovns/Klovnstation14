using System.Linq;
using Content.Shared.Physics;
using Robust.Shared.Physics;

namespace Content.Shared._KS14.Procedural;

/// <summary>Explicit native tabletop collision profile, not arbitrary permission to overlap structures.</summary>
public static class KsProcgenTabletopMachine
{
    public static bool Matches(FixturesComponent? fixtures) => fixtures?.Fixtures.Values.Any(fixture =>
        fixture.CollisionLayer == (int) CollisionGroup.TabletopMachineLayer &&
        fixture.CollisionMask == (int) CollisionGroup.TabletopMachineMask) == true;
}
