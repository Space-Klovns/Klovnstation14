using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Content.Packaging._KS14.Localization;
using Content.Shared._KS14.Localization;
using Robust.Packaging;
using Robust.Packaging.AssetProcessing;
using Robust.Packaging.AssetProcessing.Passes;

namespace Content.IntegrationTests.Tests._KS14.Localization;

public sealed class KsPrototypeNameCacheTests
{
    private static AssetFile[] Sources()
    {
        return
        [
            Text("Prototypes/test.yml", """
                - type: entity
                  id: TestBase
                  abstract: true
                  name: inherited English name
                  description: inherited English description
                - type: entity
                  id: TestChild
                  parent: TestBase
                - type: entity
                  id: TestLiteral
                  name: explicit literal
                - type: entity
                  id: TestReference
                  parent: TestBase
                - type: entity
                  id: TestEmpty
                  parent: TestBase
                - type: entity
                  id: TestReplacement
                  name: original literal
                """),
            Text("_KsModule_ReplacedPrototypes/test.yml", """
                - type: entity
                  id: TestReplacement
                  name: replaced literal
                """),
            Text("Locale/en-US/_KS14/Localization/options.ftl", "ks-ui-options-client-locale = Client language"),
            Text("Locale/fr-FR/_KS14/Localization/options.ftl", "ks-ui-options-client-locale = Langue du client"),
            Text("Locale/en-US/test.ftl", """
                ent-TestBase = English base
                    .desc = English parent description
                ent-TestReference = English reference
                    .desc = English child description
                """),
            Text("Locale/fr-FR/test.ftl", """
                ent-TestBase = base française
                    .desc = Description du parent français.
                ent-TestChild =
                    .desc = Description uniquement.
                ent-TestReference =
                    { ent-TestBase }
                ent-TestEmpty =
                    .desc = { "" }
                """),
        ];
    }

    [Test]
    public void CompilesAbstractInheritanceAttributeOnlyEntriesReferencesAndReplacements()
    {
        using var stream = new MemoryStream(KsPrototypeNameCacheCompiler.Compile(Sources()));
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(cache.Keys, Is.EquivalentTo(new[] { "en-US", "fr-FR" }));
            Assert.That(cache["fr-FR"].Names["TestChild"], Is.EqualTo("base française"));
            Assert.That(cache["fr-FR"].Names["TestReference"], Is.EqualTo("base française"));
            Assert.That(cache["fr-FR"].Names["TestLiteral"], Is.EqualTo("explicit literal"));
            Assert.That(cache["fr-FR"].Names["TestReplacement"], Is.EqualTo("replaced literal"));
            Assert.That(cache["fr-FR"].Descriptions["TestChild"], Is.EqualTo("Description uniquement."));
            Assert.That(cache["fr-FR"].Descriptions["TestReference"], Is.EqualTo("Description du parent français."));
            Assert.That(cache["fr-FR"].Descriptions["TestEmpty"], Is.Empty);
            Assert.That(cache["fr-FR"].Names.ContainsKey("TestBase"), Is.False);
            Assert.That(cache["en-US"].Names["TestChild"], Is.EqualTo("inherited English name"));
        });
    }

    /// <summary>
    ///     A partial entity changes the fields it states on the prototype it modifies, as the prototype manager does,
    ///         rather than being skipped or failing as a duplicate. One for a prototype that doesn't exist does nothing.
    /// </summary>
    [Test]
    public void PrivateModuleLocaleFilesAreInputsOfTheirCulture()
    {
        var sources = Sources().Append(Text("Prototypes/_KsModule/Locale/fr-FR/names.ftl", "ent-TestLiteral = nom du module"));

        using var stream = new MemoryStream(KsPrototypeNameCacheCompiler.Compile(sources));
        var cache = KsPrototypeNameCache.Read(stream);

        Assert.Multiple(() =>
        {
            Assert.That(cache["fr-FR"].Names["TestLiteral"], Is.EqualTo("nom du module"));
            Assert.That(cache["en-US"].Names["TestLiteral"], Is.EqualTo("explicit literal"));
        });
    }

    [Test]
    public void PartialsMergeIntoTheirOriginal()
    {
        var sources = Sources().Append(Text("Prototypes/test_partial.yml", """
            - type: !PartialOnly entity
              id: TestLiteral
              name: partial literal
            - type: !PartialOnly entity
              id: TestMissing
              name: should not exist
            """)).ToArray();

        using var stream = new MemoryStream(KsPrototypeNameCacheCompiler.Compile(sources));
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(cache["en-US"].Names["TestLiteral"], Is.EqualTo("partial literal"), "the partial's name wins");
            Assert.That(cache["en-US"].Names.ContainsKey("TestMissing"), Is.False, "a !PartialOnly with no original is ignored");
            Assert.That(cache["fr-FR"].Names["TestChild"], Is.EqualTo("base française"), "nothing else moves");
        });
    }

    [Test]
    public void CompilationIsIndependentOfInputOrder()
    {
        Assert.That(KsPrototypeNameCacheCompiler.Compile(Sources().Reverse()),
            Is.EqualTo(KsPrototypeNameCacheCompiler.Compile(Sources())));
    }

    [Test]
    public async Task PackagingFailureIsReportedToCaller()
    {
        var input = new AssetPassPipe { Name = "input" };
        var compiler = new KsPrototypeNameCachePass();
        compiler.AddDependency(input);
        AssetGraph.CalculateGraph([input, compiler], new PackageLoggerConsole());
        input.InjectFinished();
        await compiler.FinishedTask;
        Assert.Throws<InvalidDataException>(() => compiler.ThrowIfCompilationFailed());
    }

    [Test]
    public async Task PackagingPreservesSourcesAndReplacesStaleCache()
    {
        var input = new AssetPassPipe { Name = "input" };
        var compiler = new KsPrototypeNameCachePass();
        var collector = new CacheCollector();
        compiler.AddDependency(input).AddBefore(collector);
        collector.AddDependency(input);
        collector.AddDependency(compiler);
        AssetGraph.CalculateGraph([input, compiler, collector], new PackageLoggerConsole());
        foreach (var file in Sources())
            input.InjectFile(file);
        input.InjectFile(Text(KsPrototypeNameCache.ResourcePath, "stale cache"));
        input.InjectFinished();
        await collector.FinishedTask;
        compiler.ThrowIfCompilationFailed();
        Assert.That(collector.Files.Count, Is.EqualTo(Sources().Length + 1));
        using var stream = collector.Files.Single(file => file.Path == KsPrototypeNameCache.ResourcePath).Open();
        Assert.That(KsPrototypeNameCache.Read(stream)["fr-FR"].Names["TestChild"], Is.EqualTo("base française"));
    }

    private static (byte[] Cache, KsLocalizationDiagnostics Diagnostics) CompileWithDiagnostics(IEnumerable<AssetFile> sources)
    {
        var diagnostics = new KsLocalizationDiagnostics();
        return (KsPrototypeNameCacheCompiler.Compile(sources, diagnostics), diagnostics);
    }

    /// <summary>
    ///     The failure that stopped builds: a parent no file defines (a private module ahead of the public tree) used to
    ///         throw. It is a reported content problem now, and the child still gets what it can.
    /// </summary>
    [Test]
    public void MissingParentIsReportedAndTheRestStillCompiles()
    {
        var sources = Sources().Append(Text("Prototypes/test_orphan.yml", """
            - type: entity
              id: TestOrphan
              parent: [ TestBase, TestNoSuchParent ]
            """)).ToArray();

        var (bytes, diagnostics) = CompileWithDiagnostics(sources);
        using var stream = new MemoryStream(bytes);
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(diagnostics.Warnings, Has.Some.Contains("TestNoSuchParent"));
            Assert.That(cache["en-US"].Names["TestOrphan"], Is.EqualTo("inherited English name"), "the surviving parent still counts");
            Assert.That(cache["en-US"].Names["TestChild"], Is.EqualTo("inherited English name"), "unrelated prototypes are untouched");
        });
    }

    [Test]
    public void InheritanceCycleIsReportedAndBroken()
    {
        var sources = Sources().Append(Text("Prototypes/test_cycle.yml", """
            - type: entity
              id: TestCycleA
              parent: TestCycleB
              name: cycle name
            - type: entity
              id: TestCycleB
              parent: TestCycleA
            """)).ToArray();

        var (bytes, diagnostics) = CompileWithDiagnostics(sources);
        using var stream = new MemoryStream(bytes);
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(diagnostics.Warnings, Has.Some.Contains("own ancestor"));
            Assert.That(cache["en-US"].Names["TestCycleA"], Is.EqualTo("cycle name"));
            Assert.That(cache["en-US"].Names.ContainsKey("TestCycleB"), Is.True);
        });
    }

    [Test]
    public void DuplicatesAndStrayReplacementsAreReportedNotFatal()
    {
        var sources = Sources().Concat(
        [
            Text("Prototypes/test_duplicate.yml", """
                - type: entity
                  id: TestLiteral
                  name: second definition
                - type: entity
                  name: no id at all
                """),
            Text("_KsModule_ReplacedPrototypes/test_stray.yml", """
                - type: entity
                  id: TestNothingToReplace
                  name: stray
                """),
        ]).ToArray();

        var (bytes, diagnostics) = CompileWithDiagnostics(sources);
        using var stream = new MemoryStream(bytes);
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(diagnostics.Warnings, Has.Some.Contains("duplicate entity TestLiteral"));
            Assert.That(diagnostics.Warnings, Has.Some.Contains("has no id"));
            Assert.That(diagnostics.Warnings, Has.Some.Contains("TestNothingToReplace"));
            Assert.That(cache["en-US"].Names["TestLiteral"], Is.EqualTo("explicit literal"), "the first definition is kept");
            Assert.That(cache["en-US"].Names.ContainsKey("TestNothingToReplace"), Is.False);
        });
    }

    [Test]
    public void UnparseableYamlOnlyCostsItsOwnFile()
    {
        var sources = Sources().Append(Text("Prototypes/test_broken.yml", "- type: entity\n  id: [unclosed\n")).ToArray();

        var (bytes, diagnostics) = CompileWithDiagnostics(sources);
        using var stream = new MemoryStream(bytes);
        var cache = KsPrototypeNameCache.Read(stream);
        Assert.Multiple(() =>
        {
            Assert.That(diagnostics.Warnings, Has.Some.Contains("test_broken.yml"));
            Assert.That(cache["en-US"].Names["TestLiteral"], Is.EqualTo("explicit literal"));
        });
    }

    [Test]
    public void CacheReaderRejectsTruncatedAndCorruptInput()
    {
        var bytes = KsPrototypeNameCacheCompiler.Compile(Sources());
        Assert.Multiple(() =>
        {
            Assert.Throws<InvalidDataException>(() => KsPrototypeNameCache.Read(new MemoryStream(bytes[..(bytes.Length / 2)])));
            Assert.Throws<InvalidDataException>(() => KsPrototypeNameCache.Read(new MemoryStream(new byte[] { 1, 2, 3 })));
            var wrongVersion = (byte[]) bytes.Clone();
            wrongVersion[4] ^= 0xFF;
            Assert.Throws<InvalidDataException>(() => KsPrototypeNameCache.Read(new MemoryStream(wrongVersion)));
            var absurdCount = (byte[]) bytes.Clone();
            absurdCount[8 + 3] = 0x7F; // the culture count's high byte
            Assert.Throws<InvalidDataException>(() => KsPrototypeNameCache.Read(new MemoryStream(absurdCount)));
        });
    }

    // The generator: the part that runs on every build, so it must not throw, race or leave a stale cache behind.

    private static string MakeResources(string prototypes)
    {
        var root = Path.Combine(Path.GetTempPath(), "ks-namecache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Prototypes"));
        Directory.CreateDirectory(Path.Combine(root, "Locale", "en-US"));
        File.WriteAllText(Path.Combine(root, "Prototypes", "test.yml"), prototypes);
        File.WriteAllText(Path.Combine(root, "Locale", "en-US", "test.ftl"), "ent-TestA = Localised A\n");
        return root;
    }

    private const string ValidPrototypes = "- type: entity\n  id: TestA\n- type: entity\n  id: TestB\n  name: literal B\n";
    private const string DanglingPrototypes = "- type: entity\n  id: TestA\n  parent: TestMissing\n";

    [Test]
    public void GeneratorWritesThenSkipsThenRegenerates()
    {
        var root = MakeResources(ValidPrototypes);
        try
        {
            var output = Path.Combine(root, KsPrototypeNameCache.ResourcePath);
            Assert.That(KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null).Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Generated));
            using (var stream = File.OpenRead(output))
                Assert.That(KsPrototypeNameCache.Read(stream)["en-US"].Names["TestA"], Is.EqualTo("Localised A"));

            Assert.That(KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null).Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.UpToDate));
            Assert.That(KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null, force: true).Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Generated));

            File.WriteAllText(Path.Combine(root, "Locale", "en-US", "test.ftl"), "ent-TestA = Changed\n");
            Assert.That(KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null).Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Generated));
            using (var stream = File.OpenRead(output))
                Assert.That(KsPrototypeNameCache.Read(stream)["en-US"].Names["TestA"], Is.EqualTo("Changed"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void GeneratorSurvivesContentProblemsAndOnlyStrictModeFailsOnThem()
    {
        var root = MakeResources(DanglingPrototypes);
        try
        {
            var log = new StringWriter();
            var result = KsPrototypeNameCacheGenerator.Generate(root, log);
            Assert.Multiple(() =>
            {
                Assert.That(result.Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Generated));
                Assert.That(result.WarningCount, Is.EqualTo(1));
                Assert.That(log.ToString(), Does.Contain("TestMissing"));
                Assert.That(result.ExitCode(strict: false), Is.Zero, "a content problem must not fail an ordinary build");
                Assert.That(result.ExitCode(strict: true), Is.Not.Zero);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void GeneratorFailureRemovesTheStaleCacheInsteadOfThrowing()
    {
        var root = MakeResources(ValidPrototypes);
        try
        {
            Assert.That(KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null).Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Generated));
            File.Delete(Path.Combine(root, "Locale", "en-US", "test.ftl")); // no English: the compile can't proceed
            Directory.Delete(Path.Combine(root, "Locale", "en-US"));

            var result = KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null);
            Assert.Multiple(() =>
            {
                Assert.That(result.Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Failed));
                Assert.That(result.ExitCode(strict: false), Is.Zero);
                Assert.That(result.ExitCode(strict: true), Is.Not.Zero);
                Assert.That(File.Exists(Path.Combine(root, KsPrototypeNameCache.ResourcePath)), Is.False, "a stale cache must not outlive a failed compile");
                Assert.That(File.Exists(Path.Combine(root, KsPrototypeNameCache.ResourcePath + ".hash")), Is.False);
            });
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void GeneratorMissingResourceDirectoryFailsQuietly()
    {
        var result = KsPrototypeNameCacheGenerator.Generate(Path.Combine(Path.GetTempPath(), "ks-namecache-absent-" + Guid.NewGuid().ToString("N")), TextWriter.Null);
        Assert.That(result.Outcome, Is.EqualTo(KsPrototypeNameCacheOutcome.Failed));
    }

    /// <summary>The client and server builds run the generator at once; neither may corrupt or lose the cache.</summary>
    [Test]
    public async Task ConcurrentGeneratorsLeaveOneValidCache()
    {
        var root = MakeResources(ValidPrototypes);
        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => Task.Run(() => KsPrototypeNameCacheGenerator.Generate(root, TextWriter.Null))));

            Assert.Multiple(() =>
            {
                Assert.That(results.Select(result => result.Outcome), Has.None.EqualTo(KsPrototypeNameCacheOutcome.Failed));
                Assert.That(results.Count(result => result.Outcome == KsPrototypeNameCacheOutcome.Generated), Is.EqualTo(1),
                    "the lock makes every later generator find the first one's output up to date");
            });
            using var stream = File.OpenRead(Path.Combine(root, KsPrototypeNameCache.ResourcePath));
            Assert.That(KsPrototypeNameCache.Read(stream)["en-US"].Names["TestB"], Is.EqualTo("literal B"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static AssetFile Text(string path, string contents)
        => new AssetFileMemory(path, Encoding.UTF8.GetBytes(contents));

    private sealed class CacheCollector : AssetPass
    {
        public List<AssetFile> Files { get; } = [];

        protected override AssetFileAcceptResult AcceptFile(AssetFile file)
        {
            lock (Files)
                Files.Add(file);
            return AssetFileAcceptResult.Consumed;
        }
    }
}
