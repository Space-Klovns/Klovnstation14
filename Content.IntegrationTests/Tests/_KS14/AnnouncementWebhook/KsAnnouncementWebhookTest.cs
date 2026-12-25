#nullable enable
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.AnnouncementWebhook;
using Content.Shared._KS14.CCVar;
using NUnit.Framework;
using Robust.Shared.IoC;

namespace Content.IntegrationTests.Tests._KS14.AnnouncementWebhook;

/// <summary>
///     The announcement webhook over real HTTP on loopback: what it refuses, and that a refused request lets go of its
///         connection.
/// </summary>
/// <remarks>
///     On a manager of the test's own, as the server's reads its address once at startup.
/// </remarks>
[TestFixture]
[TestOf(typeof(AnnouncementWebhookManager))]
public sealed class KsAnnouncementWebhookTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const string Token = "the right token";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private AnnouncementWebhookManager _manager = default!;
    private string _url = default!;

    private async Task StartWebhookAsync()
    {
        // A free port: bind one, note it, let it go.
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        probe.Stop();

        await OverrideCVar(Side.Server, KsCCVars.AnnouncementWebhookInterface, _url);
        await OverrideCVar(Side.Server, KsCCVars.AnnouncementWebhookToken, Token);

        await Server.WaitPost(() =>
        {
            _manager = new AnnouncementWebhookManager();
            IoCManager.InjectDependencies(_manager);
            _manager.Initialize();
        });
        await SetEnabledAsync(true);
    }

    /// <summary>
    ///     What the enabled cvar does, to this manager only: the server's own would listen on the default port.
    /// </summary>
    private async Task SetEnabledAsync(bool enabled)
    {
        var onEnabledChanged = typeof(AnnouncementWebhookManager).GetMethod("OnEnabledChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Server.WaitPost(() => onEnabledChanged.Invoke(_manager, [enabled]));
        await Server.WaitRunTicks(5);
    }

    private async Task StopWebhookAsync()
    {
        await Server.WaitPost(() => _manager.Shutdown());
        await Server.WaitRunTicks(5);
    }

    /// <summary>
    ///     Sends a request while the server runs, which takes requests in on its main thread.
    /// </summary>
    /// <returns>The answer's status, or null if none came.</returns>
    private async Task<HttpStatusCode?> SendAsync(HttpClient client, HttpMethod method, string? body = null)
    {
        using var request = new HttpRequestMessage(method, _url);
        if (body != null)
            request.Content = new StringContent(body);

        var send = client.SendAsync(request);
        while (!send.IsCompleted)
        {
            await Server.WaitRunTicks(1);
            await Task.Delay(5);
        }

        if (send.IsCanceled || send.IsFaulted)
            return null;

        using var response = await send;
        return response.StatusCode;
    }

    // One connection, so that a request it wasn't let go for holds up the next.
    private static HttpClient CreateClient()
        => new(new SocketsHttpHandler { MaxConnectionsPerServer = 1, UseProxy = false }) { Timeout = RequestTimeout };

    [Test]
    public async Task ARefusedRequestLetsGoOfItsConnection()
    {
        await StartWebhookAsync();
        using var client = CreateClient();

        Assert.That(await SendAsync(client, HttpMethod.Get), Is.EqualTo(HttpStatusCode.MethodNotAllowed), "precondition: a GET is refused");
        Assert.That(await SendAsync(client, HttpMethod.Post, "null"), Is.EqualTo(HttpStatusCode.BadRequest), "the refused GET, or no data being refused, held on to the connection");
        Assert.That(await SendAsync(client, HttpMethod.Post, "{\"Token\": \"wrong\"}"), Is.EqualTo(HttpStatusCode.Unauthorized), "the refused empty request held on to the connection");
        Assert.That(await SendAsync(client, HttpMethod.Get), Is.EqualTo(HttpStatusCode.MethodNotAllowed), "the refused token held on to the connection");

        await StopWebhookAsync();
    }

    [Test]
    public async Task ARequestWithoutAMessageIsRefused()
    {
        await StartWebhookAsync();
        using var client = CreateClient();

        var withMessage = $"{{\"Token\": \"{Token}\", \"Message\": \"hello\"}}";
        var withoutMessage = $"{{\"Token\": \"{Token}\"}}";
        Assert.That(await SendAsync(client, HttpMethod.Post, withMessage), Is.EqualTo(HttpStatusCode.OK), "control: one with a message is taken");
        Assert.That(await SendAsync(client, HttpMethod.Post, withoutMessage), Is.EqualTo(HttpStatusCode.BadRequest), "a request without a message was taken");

        await StopWebhookAsync();
    }

    /// <summary>
    ///     Neither switching it off nor shutting down while it listens logs an error, which would fail the test.
    /// </summary>
    [Test]
    public async Task StoppingItIsNoError()
    {
        await StartWebhookAsync();
        using (var client = CreateClient())
            Assert.That(await SendAsync(client, HttpMethod.Get), Is.EqualTo(HttpStatusCode.MethodNotAllowed), "precondition: it listens");

        await SetEnabledAsync(false);
        using (var client = CreateClient())
            Assert.That(await SendAsync(client, HttpMethod.Get), Is.Null, "it still answers when switched off");

        await SetEnabledAsync(true);
        using (var client = CreateClient())
            Assert.That(await SendAsync(client, HttpMethod.Get), Is.EqualTo(HttpStatusCode.MethodNotAllowed), "it doesn't answer when switched on again");

        await StopWebhookAsync();
    }
}
