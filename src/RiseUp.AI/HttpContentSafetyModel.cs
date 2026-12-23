using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RiseUp.Entities.Abstractions;

namespace RiseUp.AI;

/// <summary>Opt-in connection to the operator's text moderation service.</summary>
public sealed class HttpContentSafetyModel : IContentSafetyModel, IDisposable
{
    private readonly HttpClient client;
    private readonly Uri endpoint;

    internal static Uri ValidateConfiguration(string? url, string? token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Configure an HTTPS moderation endpoint and a bearer token.");
        return uri;
    }

    public HttpContentSafetyModel(string? url, string? token, HttpMessageHandler? handler = null)
    {
        endpoint = ValidateConfiguration(url, token);
        client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 8192 };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static readonly ContentSafetyResult Unavailable = new(SafetyOutcome.Unavailable, null, "unavailable");

    public async Task<ContentSafetyResult> CheckAsync(string purpose, string text, CancellationToken ct = default)
    {
        if (purpose is not ("pitch" or "post") || string.IsNullOrWhiteSpace(text)) return Unavailable;
        try
        {
            using var response = await client.PostAsJsonAsync(endpoint, new { purpose, text }, ct);
            if (response.StatusCode != System.Net.HttpStatusCode.OK) return Unavailable;
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct),
                new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Unavailable;
            string? Field(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            var version = Field("modelVersion");
            if (string.IsNullOrWhiteSpace(version) || version.Length > 40) return Unavailable;
            return Field("decision") switch
            {
                "approve" => new(SafetyOutcome.Approve, null, version),
                "reject" => new(SafetyOutcome.Reject, Field("reasonCode") is { Length: <= 60 } code ? code : null, version),
                _ => Unavailable
            };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return Unavailable;
        }
    }

    public void Dispose() => client.Dispose();
}
