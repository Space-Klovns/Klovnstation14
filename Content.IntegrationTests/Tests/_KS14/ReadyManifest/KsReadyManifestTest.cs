#nullable enable
using System.Linq;
using Content.Client._KS14.ReadyManifest.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.ReadyManifest;
using Content.Server.GameTicking;
using Content.Client.UserInterface.ControlExtensions;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ReadyManifest;

/// <summary>
///     Who readied for what is for the lobby to see, as it changes, and for nobody once the round is on.
/// </summary>
[TestFixture]
[TestOf(typeof(ReadyManifestSystem))]
public sealed class KsReadyManifestTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, InLobby = true, Dirty = true };

    private static readonly ProtoId<JobPrototype> Passenger = "Passenger";
    private static readonly ProtoId<JobPrototype> Engineer = "StationEngineer";

    [Test]
    public async Task TheManifestIsOnlyShownInTheLobby()
    {
        await OverrideCVar(Side.Server, CCVars.CrewManifestWithoutEntity, true);

        await Request();
        Assert.That(await WindowIsOpen(), "the manifest does not open in the lobby");

        await Server.WaitPost(() => Server.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(10);
        Assert.That(await WindowIsOpen(), Is.False, "precondition: the round's start closes it");

        await Request();
        Assert.That(await WindowIsOpen(), Is.False, "the server sent the manifest in the middle of a round");
    }

    /// <summary>
    ///     An open manifest counts who readies up by how much they want each job, and stops counting them when they don't.
    /// </summary>
    [Test]
    public async Task AnOpenManifestFollowsWhoIsReady()
    {
        await OverrideCVar(Side.Server, CCVars.CrewManifestWithoutEntity, true);
        await Pair.SetJobPriorities((Passenger, JobPriority.High), (Engineer, JobPriority.Low));
        await Request();

        var passenger = await ShownFor(Passenger);
        var engineer = await ShownFor(Engineer);

        await Client.WaitPost(() => Client.Resolve<IConsoleHost>().ExecuteCommand("toggleready True"));
        await Pair.RunTicksSync(10);
        Assert.That(await ShownFor(Passenger), Does.Contain(await Text("ready-manifest-high-ready-count")), "one player wants it most of all");
        Assert.That(await ShownFor(Engineer), Does.Contain(await Text("ready-manifest-low-ready-count")), "and would settle for this");

        await Client.WaitPost(() => Client.Resolve<IConsoleHost>().ExecuteCommand("toggleready False"));
        await Pair.RunTicksSync(10);
        Assert.That(await ShownFor(Passenger), Is.EqualTo(passenger), "nobody is ready for it any more");
        Assert.That(await ShownFor(Engineer), Is.EqualTo(engineer), "nor for this");
    }

    private async Task<string> Text(string countId)
    {
        var text = string.Empty;
        await Client.WaitPost(() => text = Client.ResolveDependency<ILocalizationManager>().GetString(countId, ("count", 1)));
        return text;
    }

    /// <summary>
    ///     Every label on the job's row of the open manifest.
    /// </summary>
    private async Task<string[]> ShownFor(ProtoId<JobPrototype> job)
    {
        string[] shown = [];
        await Client.WaitAssertion(() =>
        {
            var title = Client.ResolveDependency<ILocalizationManager>().GetString("ready-manifest-job-title", ("jobTitle", CProtoMan.Index(job).LocalizedName));
            var window = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ReadyManifestUi>().Single();
            shown = window.GetControlOfType<ReadyManifestJobListing>(fullTreeSearch: true)
                .Select(listing => listing.GetControlOfType<Label>(fullTreeSearch: true).Select(label => label.Text ?? string.Empty).ToArray())
                .First(labels => labels.Contains(title));
        });
        return shown;
    }

    private async Task Request()
    {
        await Client.WaitPost(() => Client.System<Content.Client._KS14.ReadyManifest.ReadyManifestSystem>().RequestReadyManifest());
        await Pair.RunTicksSync(10);
    }

    private async Task<bool> WindowIsOpen()
    {
        var open = false;
        await Client.WaitPost(() => open = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<ReadyManifestUi>().Any());
        return open;
    }
}
