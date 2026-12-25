using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Chat.Managers;
using Content.Shared._KS14.CCVar;
using Robust.Shared.Configuration;
using HttpListener = SpaceWizards.HttpListener.HttpListener;
using HttpListenerContext = SpaceWizards.HttpListener.HttpListenerContext;
using HttpListenerRequest = SpaceWizards.HttpListener.HttpListenerRequest;
using HttpListenerResponse = SpaceWizards.HttpListener.HttpListenerResponse;

namespace Content.Server._KS14.AnnouncementWebhook;

/// <summary>
///     Manages listening on a port for HTTP POST requests
///         to make ingame server-wide announcements.
/// </summary>
public sealed partial class AnnouncementWebhookManager
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IChatManager _chatManager = default!;

    private ConcurrentQueue<string> _pendingAnnouncements = new();

    private HttpListener _httpListener = null!;
    private ISawmill _sawmill = default!;

    private bool _enabled = false;
    private bool _shutdown = false;
    private string _token = "";

    public void Initialize()
    {
        _sawmill = Logger.GetSawmill("announcement_webhook");
        _httpListener = new();

        _httpListener.Prefixes.Add(_configurationManager.GetCVar(KsCCVars.AnnouncementWebhookInterface));
        _configurationManager.OnValueChanged(KsCCVars.AnnouncementWebhookToken, (x) => _token = x, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.AnnouncementWebhookEnabled, OnEnabledChanged, invokeImmediately: true);
    }

    public void Update()
    {
        if (_pendingAnnouncements.Count == 0)
            return;

        while (_pendingAnnouncements.TryDequeue(out var message))
            _chatManager.DispatchServerAnnouncement(message);
    }

    private void OnEnabledChanged(bool enabled)
    {
        if (_shutdown)
            return;

        _enabled = enabled;

        if (enabled)
            _ = StartListeningAsync();
        else if (_httpListener.IsListening)
        {
            _httpListener.Stop();
            _sawmill.Info($"Stopped listening for announcements to forward");
        }
    }

    public async Task StartListeningAsync()
    {
        _httpListener.Start();
        _sawmill.Info($"Started listening for announcements to forward");

        while (_enabled)
        {
            try
            {
                var context = await _httpListener.GetContextAsync();
                _ = Task.Run(() => ProcessRequestAsync(context));
            }
            catch (Exception ex) when ((!_enabled || _shutdown) && ex is ObjectDisposedException or HttpListenerException)
            {
                // being switched off or shut down does this, so exit silently
                break;
            }
            catch (HttpListenerException ex)
            {
                _sawmill.Error($"Stopping AnnouncementWebhook listener loop due to HttpListenerException! Ex: {ex}");
                break;
            }
            catch (InvalidOperationException ex)
            {
                _sawmill.Error($"Stopping AnnouncementWebhook listener loop due to InvalidOperationException! Ex: {ex}");
                break;
            }
        }
    }

    public void Shutdown()
    {
        _shutdown = true;
        if (_httpListener.IsListening)
            _httpListener.Stop();

        _httpListener.Close();
    }

    private async Task ProcessRequestAsync(HttpListenerContext context)
    {
        var response = context.Response;

        try
        {
            var (statusCode, message) = await AnswerAsync(context.Request);
            response.StatusCode = statusCode;
            await WriteResponseAsync(response, message);
        }
        catch (Exception ex)
        {
            // Nobody left to answer.
            _sawmill.Warning($"Could not answer a request: {ex}");
        }
        finally
        {
            // Whatever the answer: an unclosed response holds on to its connection.
            response.Close();
        }
    }

    /// <summary>
    ///     Queues the announcement a request asks for, if it may.
    /// </summary>
    /// <returns>What to respond with.</returns>
    private async Task<(int StatusCode, string Message)> AnswerAsync(HttpListenerRequest request)
    {
        try
        {
            if (request.HttpMethod != "POST")
                return (405 /* Method Not Allowed */, "You are only allowed to use POST here");

            string body;
            using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
            {
                body = await reader.ReadToEndAsync();
            }

            var data = JsonSerializer.Deserialize<RequestData>(body);
            if (data == null)
                return (400 /* Bad Request */, "Bad data sent");

            if (data.Token != _token)
                return (401 /* Unauthorized */, "Bad API token");

            if (data.Message == null)
                return (400 /* Bad Request */, "No message sent");

            _sawmill.Info($"Received announcement message successfully: `{data.Message}`");
            _pendingAnnouncements.Enqueue(data.Message);

            return (200 /* OK */, "OK");
        }
        catch (Exception ex)
        {
            _sawmill.Error($"Exception occurred when processing request: {ex}");
            return (500 /* Internal Server Error */, "An error occurred processing request");
        }
    }

    /// <summary>
    ///     Responds with a newline.
    /// </summary>
    private static async Task WriteResponseAsync(HttpListenerResponse response, string message)
    {
        var buffer = Encoding.UTF8.GetBytes(message + '\n');
        response.ContentType = "text/plain";
        response.ContentLength64 = buffer.Length;

        await response.OutputStream.WriteAsync(buffer, new CancellationTokenSource(5000).Token);
    }

    private sealed record RequestData(string? Token, string? Message);
}
