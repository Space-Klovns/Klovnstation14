using Content.IntegrationTests.Tests.Interaction;
using NUnit.Framework;
using System.Threading.Tasks;

namespace Content.IntegrationTests.Tests._KS14.Mech;

/// <summary>
///     The locker mech is built from the construction menu: a frame of scavenged materials, screwed together into
///     the finished mech. This test drives the whole recipe through the initial construction and the final tool step,
///     so a graph that is malformed for the structure-construction flow (e.g. a tool step in the first edge, which
///     throws "Invalid first step for item recipe!") fails here rather than only when a player tries to build one.
/// </summary>
public sealed class KsLockerMechConstructionTest : InteractionTest
{
    private const string Recipe = "KsLockerMech";
    private const string Frame = "KsMechLockerFrame";
    private const string Mech = "KsMechLocker";

    [Test]
    public async Task BuildLockerMech()
    {
        await StartConstruction(Recipe);

        // Lay out the materials the player isn't holding; the initial construction gathers every material near
        // the player in one pass.
        await SpawnEntity((Cable, 20), SEntMan.GetCoordinates(PlayerCoords));
        await SpawnEntity((Rod, 5), SEntMan.GetCoordinates(PlayerCoords));
        await SpawnEntity(("Cloth", 5), SEntMan.GetCoordinates(PlayerCoords));

        // Hold steel and start the construction: Construct() consumes all four materials and raises the frame.
        await InteractUsing(Steel, 20);
        ClientAssertPrototype(Frame, Target);

        // Screw the frame together to finish the mech.
        await Interact(Screw);
        AssertPrototype(Mech);
    }
}
