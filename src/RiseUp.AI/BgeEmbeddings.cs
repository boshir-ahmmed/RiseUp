using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace RiseUp.AI;

/// <summary>Only cache embeddings for reusable topic and profile text, never questions or user IDs.</summary>
public sealed class BgeEmbeddings(LocalInference server)
{
    private readonly ConcurrentDictionary<string, float[]> cache = new();

    private int warmers;

    // Reusable batches may finish after the UI deadline. A retry then starts from cached vectors
    // instead of repeatedly timing out on the first page. Questions always obey caller cancellation.
    internal async Task<float[][]> EncodeAsync(IReadOnlyList<string> texts, bool reusable, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!reusable) return await EncodeCoreAsync(texts, false, ct);
        if (Interlocked.Increment(ref warmers) > 2)
        {
            Interlocked.Decrement(ref warmers);
            throw new InvalidOperationException("Embedding service is busy.");
        }
        var warming = WarmAsync(texts);
        _ = warming.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        return await warming.WaitAsync(ct);
    }

    private async Task<float[][]> WarmAsync(IReadOnlyList<string> texts)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { return await EncodeCoreAsync(texts, true, budget.Token); }
        finally { Interlocked.Decrement(ref warmers); }
    }

    private async Task<float[][]> EncodeCoreAsync(IReadOnlyList<string> texts, bool reusable, CancellationToken ct)
    {
        var vectors = new float[texts.Count][];
        var missing = new Dictionary<string, List<int>>();
        for (var i = 0; i < texts.Count; i++)
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texts[i])));
            if (reusable && cache.TryGetValue(key, out var vector)) vectors[i] = vector;
            else
            {
                if (!missing.TryGetValue(key, out var indices)) missing.Add(key, indices = []);
                indices.Add(i);
            }
        }
        foreach (var batch in missing.Chunk(8))
        {
            ct.ThrowIfCancellationRequested();
            var input = batch.Select(entry => texts[entry.Value[0]]).ToArray();
            var response = await server.PostAsync(18781, "embeddings",
                new { model = "bge-m3", input, encoding_format = "float" }, ct);
            var rows = response.GetProperty("data");
            var seen = new HashSet<int>();
            if (rows.GetArrayLength() != batch.Length) throw new InvalidDataException("Missing embeddings.");
            foreach (var row in rows.EnumerateArray())
            {
                var index = row.GetProperty("index").GetInt32();
                var values = row.GetProperty("embedding");
                if (index < 0 || index >= batch.Length || !seen.Add(index) || values.GetArrayLength() != 1024)
                    throw new InvalidDataException("Unexpected BGE-M3 embedding.");
                var vector = values.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                var norm = Math.Sqrt(vector.Sum(x => (double)x * x));
                if (!double.IsFinite(norm) || norm == 0) throw new InvalidDataException("Invalid embedding.");
                for (var i = 0; i < vector.Length; i++) vector[i] = (float)(vector[i] / norm);
                var entry = batch[index];
                foreach (var position in entry.Value) vectors[position] = vector;
                if (!reusable) continue;
                if (cache.Count >= 4096) cache.Clear();
                cache.TryAdd(entry.Key, vector);
            }
        }
        return vectors;
    }

    internal static double Similarity(float[] a, float[] b) =>
        Math.Clamp(a.Zip(b, (x, y) => (double)x * y).Sum(), -1, 1);
}
