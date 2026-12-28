#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Translation;
using Content.Shared._KS14.CCVar;
using NUnit.Framework;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.Tests._KS14.Translation;

/// <summary>
///     The real translator, against a stand-in for DeepL on this machine. No server: its own translator would take the key
///         as well, and ask the real one.
/// </summary>
[TestFixture]
[TestOf(typeof(DeepLTranslator))]
public sealed class KsDeepLTranslatorTest
{
    /// <summary>
    ///     A key over the monthly budget works again once the budget is raised.
    /// </summary>
    [Test]
    public async Task RaisingTheBudgetBringsASpentKeyBack()
    {
        using var deepL = new FakeDeepL();
        var configuration = FakeConfiguration.Create();
        configuration.Budget = 5;
        using var translator = new DeepLTranslator(configuration.Manager, deepL.Url);

        Assert.That(await translator.TranslateAsync("hello there", "EN", "RU", null, CancellationToken.None), Is.EqualTo("translated"), "precondition: the stand-in answers");
        Assert.That(translator.IsAvailable, Is.False, "precondition: the key is over the budget");

        configuration.Budget = 1000;
        Assert.That(translator.IsAvailable, "raising the budget did not bring the key back");
        Assert.That(await translator.TranslateAsync("hello there", "EN", "RU", null, CancellationToken.None), Is.EqualTo("translated"));
    }

    /// <summary>
    ///     A glossary that another server on the account deleted is done without.
    /// </summary>
    [Test]
    public async Task ADeletedGlossaryIsDoneWithout()
    {
        using var deepL = new FakeDeepL();
        var configuration = FakeConfiguration.Create();
        using var translator = new DeepLTranslator(configuration.Manager, deepL.Url);
        var entries = new Dictionary<string, string> { ["captain"] = "капитан" };
        await translator.SetGlossaryAsync([new KsGlossaryDictionary("EN", "RU", entries)], CancellationToken.None);

        Assert.That(await translator.TranslateAsync("hello", "EN", "RU", null, CancellationToken.None), Is.EqualTo("translated"));
        Assert.That(deepL.TranslatedWithGlossary, Is.EqualTo(1), "precondition: the glossary is used");

        deepL.GlossaryExists = false;
        Assert.That(await translator.TranslateAsync("hello", "EN", "RU", null, CancellationToken.None), Is.EqualTo("translated"), "nothing is translated without the glossary");
    }

    /// <summary>
    ///     The two cvars the translator listens to.
    /// </summary>
    [Virtual]
    public class FakeConfiguration : DispatchProxy
    {
        private Action<int>? _budgetHandler;
        private int _budget;

        public IConfigurationManager Manager => (IConfigurationManager) (object) this;

        public int Budget
        {
            set
            {
                _budget = value;
                _budgetHandler?.Invoke(value);
            }
        }

        public static FakeConfiguration Create()
        {
            return (FakeConfiguration) (object) Create<IConfigurationManager, FakeConfiguration>();
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (args![1])
            {
                case Action<int> budgetHandler when args[0] == (object) KsCCVars.TranslateMonthlyBudget:
                    _budgetHandler = budgetHandler;
                    budgetHandler(_budget);
                    break;
                case Action<string> keyHandler when args[0] == (object) KsCCVars.TranslateDeeplKey:
                    keyHandler("test:fx");
                    break;
                default:
                    throw new NotSupportedException(method?.Name);
            }

            return null;
        }
    }

    private sealed class FakeDeepL : IDisposable
    {
        private const string GlossaryId = "11111111-1111-1111-1111-111111111111";
        private readonly HttpListener _listener = new();

        public readonly string Url;
        public volatile bool GlossaryExists;
        public int TranslatedWithGlossary;

        public FakeDeepL()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Url = $"http://localhost:{((IPEndPoint) probe.LocalEndpoint).Port}";
            probe.Stop();

            _listener.Prefixes.Add($"{Url}/");
            _listener.Start();
            _ = Task.Run(Serve);
        }

        private async Task Serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception)
                {
                    return; // disposed
                }

                using var reader = new StreamReader(context.Request.InputStream);
                var (status, answer) = Answer(context.Request, await reader.ReadToEndAsync());
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
                context.Response.Close();
            }
        }

        private (int Status, string Answer) Answer(HttpListenerRequest request, string body)
        {
            var path = request.Url!.AbsolutePath;
            if (path.EndsWith("/translate"))
            {
                if (body.Contains(GlossaryId))
                {
                    if (!GlossaryExists)
                        return (404, "{\"message\":\"Glossary not found\"}");

                    TranslatedWithGlossary++;
                }

                return (200, "{\"translations\":[{\"detected_source_language\":\"EN\",\"text\":\"translated\",\"billed_characters\":5}]}");
            }

            if (request.HttpMethod == "GET")
                return (200, "{\"glossaries\":[]}");

            GlossaryExists = true;
            return (201, "{\"glossary_id\":\"" + GlossaryId + "\",\"name\":\"KS14 chat jargon\",\"creation_time\":\"2026-01-01T00:00:00Z\","
                         + "\"dictionaries\":[{\"source_lang\":\"en\",\"target_lang\":\"ru\",\"entry_count\":1}]}");
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }
}
