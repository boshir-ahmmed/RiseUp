using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RiseUp.Entities.Abstractions;

namespace RiseUp.DataAccess.Services;

public sealed class TwilioPhoneVerification(string? account, string? token, string? service) : IPhoneVerification, IDisposable
{
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
    public bool Enabled => !string.IsNullOrWhiteSpace(account) && !string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(service);
    private sealed record Reply([property: JsonPropertyName("sid")] string? Sid, [property: JsonPropertyName("status")] string? Status);

    public async Task<string?> StartAsync(string number, CancellationToken ct)
    {
        var reply = await PostAsync("Verifications", new() { ["To"] = number, ["Channel"] = "sms" }, ct);
        return reply?.Status == "pending" ? reply.Sid : null;
    }

    public async Task<bool> CheckAsync(string challenge, string code, CancellationToken ct) =>
        (await PostAsync("VerificationCheck", new() { ["VerificationSid"] = challenge, ["Code"] = code }, ct))?.Status == "approved";

    private async Task<Reply?> PostAsync(string action, Dictionary<string,string> fields, CancellationToken ct)
    {
        if (!Enabled) return null;
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://verify.twilio.com/v2/Services/{Uri.EscapeDataString(service!)}/{action}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{account}:{token}")));
        request.Content = new FormUrlEncodedContent(fields);
        try
        {
            using var response = await client.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Reply>(cancellationToken: ct) : null;
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (JsonException) { return null; }
    }
    public void Dispose() => client.Dispose();
}
