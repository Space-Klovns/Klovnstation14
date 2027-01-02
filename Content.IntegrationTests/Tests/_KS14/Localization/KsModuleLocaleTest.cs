#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Localizations;
using Robust.Shared.ContentPack;
using Robust.Shared.Localization;
using Robust.Shared.Utility;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._KS14.Localization;

/// <summary>
///     Fluent files kept in a private module's prototype folder work like files under <c>/Locale/</c>. The files here are
///         in memory, and added after startup: finding them takes a refresh and a localisation reload.
/// </summary>
public sealed class KsModuleLocaleTest : GameTest
{
    private const string Key = "ks-test-module-locale";
    private const string English = "en-US";
    private const string Russian = "ru-RU";

    private static readonly ResPath EnglishSource = new($"Prototypes/_KsModule/Locale/{English}/ks-test/ks-test.ftl");
    private static readonly ResPath RussianSource = new($"Prototypes/_KsModule/Locale/{Russian}/ks-test/ks-test.ftl");

    [Test]
    public async Task ModuleLocaleFilesResolveInTheirCultureOnServerAndClient()
    {
        var serverFiles = new MemoryContentRoot();
        var clientFiles = new MemoryContentRoot();

        try
        {
            await AssertModuleFilesResolve(Server, serverFiles);
            await AssertModuleFilesResolve(Client, clientFiles);
        }
        finally
        {
            await Server.WaitPost(serverFiles.Clear);
            await Client.WaitPost(clientFiles.Clear);
            await Server.WaitPost(Server.ResolveDependency<ContentLocalizationManager>().RefreshModuleLocales);
            await Client.WaitPost(Client.ResolveDependency<ContentLocalizationManager>().RefreshModuleLocales);
        }
    }

    private static async Task AssertModuleFilesResolve(RobustIntegrationTest.IntegrationInstance instance, MemoryContentRoot files)
    {
        await instance.WaitAssertion(() =>
        {
            var resources = instance.ResolveDependency<IResourceManager>();
            var localization = instance.ResolveDependency<ILocalizationManager>();
            var contentLocalization = instance.ResolveDependency<ContentLocalizationManager>();

            files.AddOrUpdateFile(EnglishSource, $"{Key} = from the module");
            files.AddOrUpdateFile(RussianSource, $"{Key} = из модуля");
            resources.AddRoot(ResPath.Root, files);

            contentLocalization.RefreshModuleLocales();
            var mounted = new ResPath($"/Locale/{Russian}/_KsModule/ks-test/ks-test.ftl");
            Assert.That(resources.ContentFindFiles(new ResPath($"/Locale/{Russian}")).ToArray(), Does.Contain(mounted));

            localization.ReloadLocalizations();
            using (contentLocalization.BeginCultureScope(English))
                Assert.That(localization.GetString(Key), Is.EqualTo("from the module"));

            using (contentLocalization.BeginCultureScope(Russian))
                Assert.That(localization.GetString(Key), Is.EqualTo("из модуля"));

            files.AddOrUpdateFile(EnglishSource, $"{Key} = edited in the module");
            contentLocalization.RefreshModuleLocales();
            localization.ReloadLocalizations();
            using (contentLocalization.BeginCultureScope(English))
                Assert.That(localization.GetString(Key), Is.EqualTo("edited in the module"));
        });
    }
}
