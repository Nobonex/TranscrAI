using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TranscrAI.Services;

public enum OpenAiRoute { ChatGpt, ApiKey }

public sealed record ChatGptAccount(string ClientId, string Subject, string Label, string? AccessToken,
    string? RefreshToken, string? IdToken, DateTimeOffset ExpiresAt, string[]? Scopes = null)
{
    public override string ToString() => Label;
    public bool CanUsePlan => Scopes?.Contains(OpenAiConnections.PlanScope) == true;
}

public sealed class OpenAiConnections(HttpClient http, ISecureStorage storage, ILauncher launcher)
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string TokenEndpoint = Issuer + "/api/accounts/oauth/token";
    private const string Discovery = Issuer + "/.well-known/openid-configuration";
    internal const string PlanScope = "chatgpt.tokens.use.direct";
    internal static TimeSpan SignInTimeout => TimeSpan.FromMinutes(OperatingSystem.IsAndroid() ? 8 : 4);
    private const string AccountKey = "openai.chatgpt.accounts";
    private const string ApiKey = "openai.platform.key";
    private const string PendingSignInKey = "openai.chatgpt.pending-sign-in";
    private readonly SemaphoreSlim _credentials = new(1, 1);
    private readonly SemaphoreSlim _signIn = new(1, 1);
    private SignInCallback? _pendingCallback;

    public Task<string?> GetApiKeyAsync() => storage.GetAsync(ApiKey);
    public Task SaveApiKeyAsync(string key) => storage.SetAsync(ApiKey, key.Trim());
    public void RemoveApiKey() => storage.Remove(ApiKey);

    public async Task<ChatGptAccount[]> AccountsAsync()
    {
        var stored = await storage.GetAsync(AccountKey);
        return stored is null ? [] : JsonSerializer.Deserialize<ChatGptAccount[]>(stored) ?? [];
    }

    public async Task<ChatGptAccount> SignInAsync(string? clientId, CancellationToken token, Action? onCallback = null)
    {
        await _signIn.WaitAsync(token);
        var savedAttempt = false;
        try
        {
            var old = (await AccountsAsync()).SingleOrDefault(account => account.ClientId == clientId);
            var hostId = Preferences.Default.Get("openai.host", "");
            if (hostId.Length == 0)
            {
                hostId = $"urn:uuid:{Guid.NewGuid():D}";
                Preferences.Default.Set("openai.host", hostId);
            }

            using var listener = OpenLoopback(out var origin);
            var attempt = new SignInAttempt(old?.ClientId, origin + "auth/callback", RandomValue(), RandomValue(),
                RandomValue(), DateTimeOffset.UtcNow.Add(SignInTimeout));
            var pending = new SignInCallback(attempt);
            _pendingCallback = pending;
            var args = new Dictionary<string, string>
            {
                ["client_id"] = old?.ClientId ?? "dynamic_agent_client",
                ["ext_agent_host_id"] = hostId,
                ["response_type"] = "code",
                ["redirect_uri"] = attempt.Redirect,
                ["scope"] = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct",
                ["resource"] = Resource,
                ["state"] = attempt.State,
                ["nonce"] = attempt.Nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(attempt.Verifier)))
            };
            if (old is null)
                args["agent_name_hint"] = "TranscrAI";
            if (old is { CanUsePlan: false })
                args["prompt"] = "consent";
            else if (old?.IdToken is { } hint)
                args["id_token_hint"] = hint;

            var query = string.Join("&", args.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
            var authorizationUri = new Uri($"{Issuer}/api/accounts/authorize?{query}");
#if ANDROID
            // Android can stop the process while the system browser is handling sign-in.
            await storage.SetAsync(PendingSignInKey, JsonSerializer.Serialize(attempt));
            savedAttempt = true;
            using var foreground = await AndroidSignInForegroundService.TryStartAsync(token);
            using var browser = await AndroidSignInBrowser.TryOpenAsync(authorizationUri, token);
            if (browser is null && !await launcher.OpenAsync(authorizationUri))
#else
            if (!await launcher.OpenAsync(authorizationUri))
#endif
                throw new InvalidOperationException("De browser kon niet worden geopend.");

            var result = await pending.ReceiveAsync(listener, token);
            _pendingCallback = null;
            if (savedAttempt)
            {
                storage.Remove(PendingSignInKey);
                savedAttempt = false;
            }
            onCallback?.Invoke();
            return await CompleteSignInAsync(attempt, result, old, token);
        }
        finally
        {
            _pendingCallback = null;
            try
            {
                if (savedAttempt)
                    storage.Remove(PendingSignInKey);
            }
            finally { _signIn.Release(); }
        }
    }

    internal bool TrySubmitSignInAddress(string? text) =>
        ParseSignInAddress(text) is { } address && _pendingCallback?.TrySubmit(address) == true;

    internal async Task<bool> HasRecoverableSignInAsync()
    {
        if (!OperatingSystem.IsAndroid() || !await _signIn.WaitAsync(0))
            return false;
        try { return await ReadPendingSignInAsync() is not null; }
        finally { _signIn.Release(); }
    }

    internal async Task<ChatGptAccount?> ResumeSignInAsync(string? text, CancellationToken token, Action onCallback)
    {
        if (!OperatingSystem.IsAndroid() || ParseSignInAddress(text) is not { } address)
            return null;

        await _signIn.WaitAsync(token);
        try
        {
            var attempt = await ReadPendingSignInAsync();
            if (attempt is null || ReadSignInCallback(attempt, address) is not { } result)
                return null;

            storage.Remove(PendingSignInKey);
            onCallback();
            var old = attempt.ClientId is null ? null : (await AccountsAsync())
                .SingleOrDefault(account => account.ClientId == attempt.ClientId);
            if (attempt.ClientId is not null && old is null)
                throw new InvalidOperationException("De ChatGPT-registratie is niet meer beschikbaar. Start de aanmelding opnieuw.");

            return await CompleteSignInAsync(attempt, result, old, token);
        }
        finally { _signIn.Release(); }
    }

    private async Task<SignInAttempt?> ReadPendingSignInAsync()
    {
        var stored = await storage.GetAsync(PendingSignInKey);
        if (stored is null)
            return null;

        var attempt = JsonSerializer.Deserialize<SignInAttempt>(stored);
        if (attempt is not null && attempt.ExpiresAt > DateTimeOffset.UtcNow)
            return attempt;

        storage.Remove(PendingSignInKey);
        return null;
    }

    private async Task<ChatGptAccount> CompleteSignInAsync(SignInAttempt attempt, NameValueCollection result,
        ChatGptAccount? old, CancellationToken token)
    {
        if (result["error"] == "access_denied")
            throw new InvalidOperationException("De aanmelding of abonnementstoestemming is geweigerd in ChatGPT.");
        if (result["error"] is not null)
            throw new InvalidOperationException("ChatGPT heeft de aanmelding of toestemming niet voltooid.");
        var code = result["code"] ?? throw new InvalidOperationException("Geen aanmeldcode ontvangen.");
        var issued = result["client_id"] ?? attempt.ClientId ?? "";
        if (issued.Length == 0 || issued.Length > 256 || issued == "dynamic_agent_client" ||
            (attempt.ClientId is not null && issued != attempt.ClientId))
            throw new InvalidOperationException("ChatGPT heeft geen geldige appregistratie teruggegeven.");

        using var credentials = await ExchangeAsync(new()
        {
            ["grant_type"] = "authorization_code", ["client_id"] = issued, ["code"] = code,
            ["code_verifier"] = attempt.Verifier, ["redirect_uri"] = attempt.Redirect, ["resource"] = Resource
        }, token);
        var idToken = Required(credentials.RootElement, "id_token");
        var identity = await ValidateAsync(idToken, issued, attempt.Nonce, token);
        if (old is not null && old.Subject != identity.Subject)
            throw new InvalidOperationException("De aangemelde account hoort niet bij deze registratie.");

        var account = ReadCredentials(credentials.RootElement,
            new ChatGptAccount(issued, identity.Subject, identity.Label, null, null, idToken, default), true);
        await _credentials.WaitAsync(token);
        try
        {
            await using var mutex = await LockRefreshAsync(token);
            await ReplaceAsync(account);
        }
        finally { _credentials.Release(); }
        return account;
    }

    public async Task<string> BearerAsync(OpenAiRoute route, string? clientId, CancellationToken token)
    {
        if (route == OpenAiRoute.ApiKey)
            return await GetApiKeyAsync() ?? throw new InvalidOperationException("Voeg eerst een OpenAI API-sleutel toe.");

        await _credentials.WaitAsync(token);
        try
        {
            // A second app process must not race the rotating refresh token.
            await using var mutex = await LockRefreshAsync(token);
            var account = (await AccountsAsync()).SingleOrDefault(item => item.ClientId == clientId);
            if (account?.AccessToken is null)
                throw new InvalidOperationException("Meld je aan met ChatGPT.");
            if (!account.CanUsePlan)
                throw new InvalidOperationException("Geef toestemming voor gebruik van je ChatGPT-abonnement.");
            if (account.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
                return account.AccessToken;
            if (account.RefreshToken is null)
            {
                await ReplaceAsync(account with { AccessToken = null, ExpiresAt = default });
                throw new InvalidOperationException("De ChatGPT-sessie is verlopen. Meld je opnieuw aan.");
            }

            try
            {
                using var credentials = await ExchangeAsync(new()
                {
                    ["grant_type"] = "refresh_token", ["client_id"] = account.ClientId,
                    ["refresh_token"] = account.RefreshToken, ["resource"] = Resource
                }, token);
                account = ReadCredentials(credentials.RootElement, account, false);
                await ReplaceAsync(account);
                if (!account.CanUsePlan)
                    throw new InvalidOperationException("Geef opnieuw toestemming voor gebruik van je ChatGPT-abonnement.");
                return account.AccessToken!;
            }
            catch (ExpiredRefreshTokenException)
            {
                await ReplaceAsync(account with { AccessToken = null, RefreshToken = null, ExpiresAt = default });
                throw new InvalidOperationException("De ChatGPT-sessie is verlopen. Meld je opnieuw aan.");
            }
        }
        finally { _credentials.Release(); }
    }

    public async Task<bool> SignOutAsync(string clientId, CancellationToken token)
    {
        await _credentials.WaitAsync(token);
        try
        {
            await using var mutex = await LockRefreshAsync(token);
            var account = (await AccountsAsync()).SingleOrDefault(item => item.ClientId == clientId);
            if (account is null)
                return true;

            var revoked = account.RefreshToken is null;
            try
            {
                if (account.RefreshToken is { } refreshToken)
                {
                    var endpoint = await DiscoverAsync("revocation_endpoint", token);
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        if (attempt != 0)
                            await Task.Delay(TimeSpan.FromMilliseconds(500), token);
                        try
                        {
                            using var request = new FormUrlEncodedContent(new Dictionary<string, string>
                            {
                                ["token"] = refreshToken, ["token_type_hint"] = "refresh_token",
                                ["client_id"] = account.ClientId
                            });
                            using var response = await http.PostAsync(endpoint, request, token);
                            revoked = response.StatusCode == HttpStatusCode.OK;
                            if ((int)response.StatusCode < 500)
                                break;
                        }
                        catch (HttpRequestException) when (attempt == 0) { }
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException) { }
            await ReplaceAsync(account with { AccessToken = null, RefreshToken = null, IdToken = null, ExpiresAt = default });
            return revoked;
        }
        finally { _credentials.Release(); }
    }

    private async Task<(string Subject, string Label)> ValidateAsync(string jwt, string clientId, string nonce,
        CancellationToken token)
    {
        var endpoint = await DiscoverAsync("jwks_uri", token);
        var keys = new JsonWebKeySet(await http.GetStringAsync(endpoint, token));
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var validation = await handler.ValidateTokenAsync(jwt, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = clientId,
            IssuerSigningKeys = keys.GetSigningKeys(),
            ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        });
        if (!validation.IsValid || validation.SecurityToken is not JsonWebToken verified ||
            !verified.TryGetClaim("nonce", out var returnedNonce) || returnedNonce.Value != nonce ||
            string.IsNullOrWhiteSpace(verified.Subject))
            throw new InvalidOperationException("Het ChatGPT-identiteitstoken kon niet worden gevalideerd.");

        return (verified.Subject, verified.TryGetClaim("email", out var email) ? email.Value : "ChatGPT");
    }

    private async Task<Uri> DiscoverAsync(string property, CancellationToken token)
    {
        using var configuration = JsonDocument.Parse(await http.GetStringAsync(Discovery, token));
        var url = new Uri(Required(configuration.RootElement, property));
        if (url.Scheme != "https" || url.Host != "auth.openai.com" || !url.IsDefaultPort)
            throw new InvalidOperationException("Onverwachte OpenAI-aanmeldconfiguratie.");
        return url;
    }

    private async Task<JsonDocument> ExchangeAsync(Dictionary<string, string> fields, CancellationToken token)
    {
        using var body = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync(TokenEndpoint, body, token);
        if (!response.IsSuccessStatusCode)
        {
            if (fields["grant_type"] == "refresh_token" && (int)response.StatusCode is >= 400 and < 500)
            {
                using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                if (error.RootElement.ValueKind == JsonValueKind.Object &&
                    error.RootElement.TryGetProperty("error", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    if (value.GetString() is "invalid_grant" or "invalid_refresh_token" or "token_expired" or "refresh_token_expired" or
                        "refresh_token_invalidated" or "refresh_token_reused")
                        throw new ExpiredRefreshTokenException();
                    if (value.GetString() == "invalid_client")
                        throw new InvalidOperationException("ChatGPT accepteert de appregistratie niet.");
                }
            }
            throw new InvalidOperationException(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
                ? "ChatGPT-toegang is verlopen of geweigerd. Meld je opnieuw aan."
                : "ChatGPT-aanmelding is tijdelijk niet beschikbaar.");
        }
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
    }

    private async Task ReplaceAsync(ChatGptAccount account)
    {
        var accounts = (await AccountsAsync()).Where(item => item.ClientId != account.ClientId).Append(account).ToArray();
        await storage.SetAsync(AccountKey, JsonSerializer.Serialize(accounts));
    }

    private static ChatGptAccount ReadCredentials(JsonElement body, ChatGptAccount account, bool initial)
    {
        if (!string.Equals(Required(body, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ChatGPT gaf een niet-ondersteund tokentype terug.");
        var scopes = body.TryGetProperty("scope", out var scope)
            ? (scope.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : initial ? [] : account.Scopes;
        return account with
        {
            AccessToken = Required(body, "access_token"),
            RefreshToken = body.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : account.RefreshToken,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(body.GetProperty("expires_in").GetInt32()),
            Scopes = scopes
        };
    }

    private sealed class ExpiredRefreshTokenException : Exception;

    private static string Required(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.GetString() is { Length: > 0 } text
            ? text : throw new InvalidOperationException("OpenAI gaf een onvolledig aanmeldantwoord terug.");

    private static string RandomValue() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private sealed record SignInAttempt(string? ClientId, string Redirect, string State, string Nonce, string Verifier,
        DateTimeOffset ExpiresAt);

    private static Uri? ParseSignInAddress(string? text) =>
        text is { Length: > 0 and <= 8192 } && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var address)
            ? address : null;

    private static NameValueCollection? ReadSignInCallback(SignInAttempt attempt, Uri? address)
    {
        if (address is null || address.Fragment.Length != 0 ||
            !address.AbsoluteUri.StartsWith(attempt.Redirect + "?", StringComparison.Ordinal))
            return null;

        var query = HttpUtility.ParseQueryString(address.Query);
        var returnedState = query["state"];
        if (returnedState is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(attempt.State), Encoding.UTF8.GetBytes(returnedState)))
            return null;

        return string.IsNullOrEmpty(query["code"]) && string.IsNullOrEmpty(query["error"]) ? null : query;
    }

    private sealed class SignInCallback(SignInAttempt attempt)
    {
        private readonly TaskCompletionSource<NameValueCollection> _pasted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal bool TrySubmit(Uri address) => ReadSignInCallback(attempt, address) is { } result && _pasted.TrySetResult(result);

        internal async Task<NameValueCollection> ReceiveAsync(HttpListener listener, CancellationToken token)
        {
            var browser = ReadBrowserAsync(listener, token);
            try
            {
                var completed = await Task.WhenAny(browser, _pasted.Task).WaitAsync(token);
                return await completed;
            }
            finally
            {
                listener.Close();
                await ((Task)browser).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        private async Task<NameValueCollection> ReadBrowserAsync(HttpListener listener, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var context = await listener.GetContextAsync();
                var request = context.Request;
                var result = request.HttpMethod == "GET" ? ReadSignInCallback(attempt, request.Url) : null;
                context.Response.StatusCode = result is null ? 400 : 200;
                context.Response.ContentType = "text/plain; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                var page = Encoding.UTF8.GetBytes(result is null ? "Ongeldige aanmeldcallback." :
                    "Ga terug naar TranscrAI om de aanmelding af te ronden.");
                context.Response.ContentLength64 = page.Length;
                try { await context.Response.OutputStream.WriteAsync(page, token); }
                catch (HttpListenerException) { }
                finally { context.Response.Close(); }
                if (result is not null)
                    return result;
            }
        }
    }

    private static HttpListener OpenLoopback(out string origin)
    {
        var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        origin = $"http://127.0.0.1:{((IPEndPoint)port.LocalEndpoint).Port}/";
        port.Stop();
        var listener = new HttpListener { IgnoreWriteExceptions = true };
        try { listener.Prefixes.Add(origin); listener.Start(); return listener; }
        catch { listener.Close(); throw; }
    }

    private static async Task<FileStream> LockRefreshAsync(CancellationToken token)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "openai.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
            {
                await Task.Delay(150, token);
            }
        }
    }
}
