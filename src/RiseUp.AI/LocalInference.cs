using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace RiseUp.AI;

/// <summary>Private llama.cpp listeners started by tools/ai/run.py. No redirects, proxies or remote hosts.</summary>
public sealed class LocalInference : IDisposable
{
    private readonly HttpClient client;
    public LocalInference(string token, HttpMessageHandler? handler = null)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Local AI requires Ai:LocalToken. Start RiseUp through tools/ai/run.py.");
        client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 2
        }) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 512 * 1024 };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    internal async Task<JsonElement> PostAsync(int port, string path, object payload, CancellationToken ct)
    {
        using var result = await client.PostAsJsonAsync($"http://127.0.0.1:{port}/v1/{path}", payload, ct);
        result.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(ct),
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 12 });
        return document.RootElement.Clone();
    }

    internal async Task<string> GenerateAsync(bool guard, string input, string? system, CancellationToken ct,
        IEnumerable<(string Question, string Answer)>? examples = null)
    {
        var messages = new List<object>();
        if (system != null) messages.Add(new { role = "system", content = system });
        foreach (var (question, answer) in examples ?? [])
        {
            messages.Add(new { role = "user", content = question });
            messages.Add(new { role = "assistant", content = answer });
        }
        messages.Add(new { role = "user", content = input.Replace("<|", "< |").Replace("|>", "| >") });
        var model = guard ? "qwen3guard" : "qwen3-instruct";
        var result = await PostAsync(guard ? 18782 : 18783, "chat/completions",
            new { model, messages, temperature = 0, max_tokens = guard ? 64 : 224, stream = false }, ct);
        var choices = result.GetProperty("choices");
        if (result.GetProperty("model").GetString() != model || choices.GetArrayLength() != 1 ||
            choices[0].GetProperty("finish_reason").GetString() != "stop")
            throw new InvalidDataException("Unexpected model or incomplete generation.");
        return choices[0].GetProperty("message").GetProperty("content").GetString()?.Trim() ?? "";
    }

    public void Dispose() => client.Dispose();
}
