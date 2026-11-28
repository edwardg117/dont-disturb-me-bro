using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace DndTray.Teams;

public enum PresenceOutcome { Ok, NotSignedIn, NotConfigured, Error }

public record PresenceResult(PresenceOutcome Outcome, string? Availability);

public interface IPresenceSource
{
    Task<PresenceResult> GetAsync(CancellationToken ct);
}

/// <summary>
/// Signs the user in with MSAL (system browser, token cache encrypted with DPAPI under <c>%LocalAppData%\DndSign</c>)
/// and reads their availability from Microsoft Graph. With an empty client or tenant ID MSAL is never created.
/// Tokens are never logged or shown.
/// </summary>
public sealed class PresenceClient : IPresenceSource
{
    private const string PresenceUrl = "https://graph.microsoft.com/v1.0/me/presence";
    private const string CacheFileName = "msal-cache.bin";
    private static readonly string[] Scopes = ["Presence.Read"];
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    // One client for the life of the app.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private readonly IPublicClientApplication? _app;
    private readonly bool _configured;
    private readonly Lazy<Task> _cacheReady;
    private int _signingIn;

    public PresenceClient(string clientId, string tenantId)
    {
        _configured = !string.IsNullOrWhiteSpace(clientId) && !string.IsNullOrWhiteSpace(tenantId);
        _cacheReady = new Lazy<Task>(RegisterCacheAsync);
        if (!_configured)
        {
            return;
        }

        try
        {
            _app = PublicClientApplicationBuilder.Create(clientId.Trim())
                .WithAuthority(AzureCloudInstance.AzurePublic, tenantId.Trim())
                .WithRedirectUri("http://localhost")
                .Build();
        }
        catch (Exception)
        {
            _app = null; // malformed IDs: every call reports Error
        }
    }

    /// <summary>Opens the system browser to sign in. Returns false on cancel, failure, not set up, or a sign-in already open.</summary>
    public async Task<bool> SignInInteractiveAsync()
    {
        if (_app is null || Interlocked.Exchange(ref _signingIn, 1) == 1)
        {
            return false;
        }

        try
        {
            await _cacheReady.Value.ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(SignInTimeout);
            await _app.AcquireTokenInteractive(Scopes)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(timeout.Token)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            Volatile.Write(ref _signingIn, 0);
        }
    }

    public async Task<PresenceResult> GetAsync(CancellationToken ct)
    {
        if (!_configured)
        {
            return new PresenceResult(PresenceOutcome.NotConfigured, null);
        }

        if (_app is null)
        {
            return new PresenceResult(PresenceOutcome.Error, null);
        }

        string token;
        try
        {
            await _cacheReady.Value.ConfigureAwait(false);
            var accounts = await _app.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault();
            if (account is null)
            {
                return new PresenceResult(PresenceOutcome.NotSignedIn, null);
            }

            var auth = await _app.AcquireTokenSilent(Scopes, account).ExecuteAsync(ct).ConfigureAwait(false);
            token = auth.AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            return new PresenceResult(PresenceOutcome.NotSignedIn, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new PresenceResult(PresenceOutcome.Error, null);
        }

        return await FetchAsync(Http, token, ct).ConfigureAwait(false);
    }

    /// <summary>GETs presence with <paramref name="token"/>. Any failure is <see cref="PresenceOutcome.Error"/>, except cancellation by <paramref name="ct"/>.</summary>
    internal static async Task<PresenceResult> FetchAsync(HttpClient http, string token, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, PresenceUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return Parse(response.StatusCode, body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new PresenceResult(PresenceOutcome.Error, null); // network failure or HttpClient timeout
        }
    }

    /// <summary>Maps a Graph response to a result: only 200 with a string <c>availability</c> is Ok.</summary>
    internal static PresenceResult Parse(HttpStatusCode status, string body)
    {
        if (status != HttpStatusCode.OK)
        {
            return new PresenceResult(PresenceOutcome.Error, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("availability", out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                return new PresenceResult(PresenceOutcome.Ok, value.GetString());
            }
        }
        catch (JsonException)
        {
        }

        return new PresenceResult(PresenceOutcome.Error, null);
    }

    /// <summary>Reads <c>ClientId</c> and <c>TenantId</c>; a missing or malformed file or value gives empty strings.</summary>
    internal static (string ClientId, string TenantId) LoadIds(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ("", "");
            }

            return (Read(doc.RootElement, "ClientId"), Read(doc.RootElement, "TenantId"));
        }
        catch (Exception)
        {
            return ("", "");
        }

        static string Read(JsonElement root, string name) =>
            root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    }

    /// <summary>Hooks the persistent cache into MSAL once. If that fails, sign-in still works for this run only.</summary>
    private async Task RegisterCacheAsync()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DndSign");
            Directory.CreateDirectory(dir);
            var props = new StorageCreationPropertiesBuilder(CacheFileName, dir).Build(); // DPAPI on Windows
            var helper = await MsalCacheHelper.CreateAsync(props).ConfigureAwait(false);
            helper.RegisterCache(_app!.UserTokenCache);
        }
        catch (Exception)
        {
        }
    }
}
