using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrainingProject.Web.Common.Services;

/// <summary>
/// Base HTTP client with Bearer token management and transparent refresh.
/// Each Web frontend derives from this and adds its own domain-specific methods.
/// </summary>
public abstract class ApiClientBase : IAuthApiClient
{
    protected readonly HttpClient Http;
    private readonly ITokenStorageService _tokenStorage;

    // Prevents concurrent refresh calls from the same session racing each other
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);

    protected static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    protected ApiClientBase(HttpClient http, ITokenStorageService tokenStorage)
    {
        Http = http;
        _tokenStorage = tokenStorage;
    }

    // Auth

    public async Task<ApiResult<AuthTokens>> LoginAsync(string email, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/login")
        {
            Content = JsonContent.Create(new { email, password })
        };
        var response = await SendSafelyAsync(Http, request);

        if (!response.IsSuccessStatusCode)
        {
            var error = response.StatusCode == HttpStatusCode.ServiceUnavailable
                ? "The server is unavailable. Please try again shortly."
                : await GetErrorMessage(response) ?? "Invalid email or password.";
            return new ApiResult<AuthTokens>(null, false, error);
        }

        var tokens = await ReadAuthResponse(response);
        return new ApiResult<AuthTokens>(tokens, tokens is not null,
            tokens is null ? "Failed to read auth response." : null);
    }

    public async Task<ApiResult<AuthTokens>> RegisterAsync(string email, string password, string displayName)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/register")
        {
            Content = JsonContent.Create(new { email, password, displayName })
        };
        var response = await SendSafelyAsync(Http, request);

        if (!response.IsSuccessStatusCode)
        {
            var error = response.StatusCode == HttpStatusCode.ServiceUnavailable
                ? "The server is unavailable. Please try again shortly."
                : await GetErrorMessage(response) ?? "Registration failed.";
            return new ApiResult<AuthTokens>(null, false, error);
        }

        var tokens = await ReadAuthResponse(response);
        return new ApiResult<AuthTokens>(tokens, tokens is not null,
            tokens is null ? "Failed to read auth response." : null);
    }

    public async Task RevokeTokenAsync(string refreshToken)
    {
        var accessToken = _tokenStorage.GetAccessToken();
        var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/revoke");
        request.Content = JsonContent.Create(new { refreshToken });
        if (accessToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        await SendSafelyAsync(Http, request);
    }

    // Core send with Bearer + 401 retry

    protected Task<HttpResponseMessage?> SendWithAuthAsync(
        HttpMethod method, string url, object? body = null)
        => SendWithAuthAsync(Http, method, url, body);

    // Overload that targets a caller-supplied HttpClient (e.g. an un-resilient
    // long-poll client for admin DLQ replay, which exceeds the standard
    // resilience AttemptTimeout). Refresh still goes through the primary
    // client — refresh is fast and benefits from retries.
    protected async Task<HttpResponseMessage?> SendWithAuthAsync(
        HttpClient client, HttpMethod method, string url, object? body = null)
    {
        await ProactiveRefreshIfNeededAsync();

        var response = await BuildAndSend(client, method, url, body);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        var refreshed = await TryRefreshAsync();
        if (!refreshed) return response;

        return await BuildAndSend(client, method, url, body);
    }

    private async Task<HttpResponseMessage> BuildAndSend(HttpClient client, HttpMethod method, string url, object? body)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        var token = _tokenStorage.GetAccessToken();
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return await SendSafelyAsync(client, request);
    }

    // Convert transport/resilience failures into synthetic HTTP responses so
    // every caller can stay on the response-status code path (and surface a
    // clean "server unavailable" message instead of propagating a raw
    // BrokenCircuitException / HttpRequestException up to the error page).
    // The 503 synthesis also means TryRefreshAsync's `!IsSuccessStatusCode`
    // path still fires, so a transient outage never leaves the user with a
    // 500 when a clean re-auth prompt is the right outcome.
    private static async Task<HttpResponseMessage> SendSafelyAsync(HttpClient client, HttpRequestMessage request)
    {
        try
        {
            return await client.SendAsync(request);
        }
        catch (TaskCanceledException)
        {
            return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
        }
        catch (HttpRequestException)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
        catch (Exception ex) when (IsPollyRejection(ex))
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }

    // StandardResilienceHandler throws Polly-rooted exceptions
    // (BrokenCircuitException, IsolatedCircuitException, TimeoutRejectedException)
    // when the pipeline rejects a request. Match by namespace to avoid taking
    // a direct Polly package dependency on this shared library.
    private static bool IsPollyRejection(Exception ex)
        => ex.GetType().Namespace?.StartsWith("Polly", StringComparison.Ordinal) == true;

    private async Task ProactiveRefreshIfNeededAsync()
    {
        var expiry = _tokenStorage.GetAccessTokenExpiry();
        if (expiry is null || expiry.Value > DateTime.UtcNow.AddSeconds(60))
            return;

        await TryRefreshAsync();
    }

    private async Task<bool> TryRefreshAsync()
    {
        await RefreshLock.WaitAsync();
        try
        {
            // Re-check after acquiring lock — another thread may have already refreshed
            var expiry = _tokenStorage.GetAccessTokenExpiry();
            if (expiry is not null && expiry.Value > DateTime.UtcNow.AddSeconds(60))
                return true;

            var refreshToken = _tokenStorage.GetRefreshToken();
            if (string.IsNullOrEmpty(refreshToken)) return false;

            // Direct call — does NOT go through SendWithAuthAsync to avoid recursion.
            // Synthetic 503 on transport/circuit failure falls through the same
            // "return false" branch, so an outage during refresh degrades to a
            // normal re-auth prompt instead of an unhandled exception.
            var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/refresh")
            {
                Content = JsonContent.Create(new { refreshToken })
            };
            var response = await SendSafelyAsync(Http, request);

            if (!response.IsSuccessStatusCode) return false;

            var tokens = await ReadAuthResponse(response);
            if (tokens is null) return false;

            _tokenStorage.StoreTokens(
                tokens.AccessToken,
                tokens.RefreshToken,
                DateTime.UtcNow.AddSeconds(tokens.ExpiresIn));

            return true;
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    protected static async Task<AuthTokens?> ReadAuthResponse(HttpResponseMessage response)
    {
        var doc = await JsonSerializer.DeserializeAsync<JsonElement>(
            await response.Content.ReadAsStreamAsync(), JsonOpts);

        var access = doc.GetProperty("accessToken").GetString();
        var refresh = doc.GetProperty("refreshToken").GetString();
        var expiresIn = doc.GetProperty("expiresIn").GetInt32();

        if (access is null || refresh is null) return null;
        return new AuthTokens(access, refresh, expiresIn);
    }

    protected static async Task<string?> GetErrorMessage(HttpResponseMessage response)
    {
        try
        {
            var content = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(content);
            if (doc.RootElement.TryGetProperty("message", out var messageProp))
                return messageProp.GetString();
            if (doc.RootElement.TryGetProperty("errors", out var errorsProp))
            {
                if (errorsProp.ValueKind == JsonValueKind.Array)
                    return string.Join(" ", errorsProp.EnumerateArray().Select(e => e.GetString()));
                return errorsProp.GetString();
            }
        }
        catch
        {
            /* ignored */
        }

        return null;
    }
}
