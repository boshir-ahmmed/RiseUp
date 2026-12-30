using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace RiseUp.AI;

/// <summary>
/// Only cache embeddings for reusable topic and profile text, never questions or user IDs. The optional file holds
/// text hashes and vectors so the next start is quick. It is rebuilt every 30 days to drop profiles that are gone.
/// </summary>
public sealed class BgeEmbeddings
{
    private const string Format = "riseup bge-m3-q8_0 aa473d51 v1";
    private const int Capacity = 4096;
    private readonly LocalInference server;
    private readonly string? file;
    private readonly Lock saving = new();
    private readonly ConcurrentDictionary<string, float[]> cache = new();
    private DateTime created = DateTime.UtcNow;
    private int unsaved;

    public BgeEmbeddings(LocalInference server, string? file = null)
    {
        this.server = server;
        this.file = file;
        Load();
    }

    private void Load()
    {
        if (!File.Exists(file)) return;
        try
        {
            using var reader = new BinaryReader(File.OpenRead(file));
            if (reader.ReadString() != Format) return;
            var date = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            var count = reader.ReadInt32();
            if (date > DateTime.UtcNow || date < DateTime.UtcNow.AddDays(-30) || count is < 0 or > Capacity) return;
            var loaded = new Dictionary<string, float[]>(count);
            for (var n = 0; n < count; n++)
            {
                var key = reader.ReadString();
                var vector = new float[1024];
                var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(vector.AsSpan());
                reader.BaseStream.ReadExactly(bytes);
                if (key.Length != 64 || !(Math.Abs(Similarity(vector, vector) - 1) < .001)) return;
                loaded[key] = vector;
            }
            foreach (var (key, vector) in loaded) cache[key] = vector;
            created = date;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or FormatException) { /* Rebuilt from the model. */ }
    }

    private void Save()
    {
        if (file == null || Interlocked.Exchange(ref unsaved, 0) == 0) return;
        lock (saving)
        {
            try
            {
                var partial = file + ".part";
                using (var writer = new BinaryWriter(File.Create(partial)))
                {
                    var rows = cache.ToArray();
                    writer.Write(Format);
                    writer.Write(created.Ticks);
                    writer.Write(rows.Length);
                    foreach (var (key, vector) in rows)
                    {
                        writer.Write(key);
                        writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(vector.AsSpan()));
                    }
                }
                File.Move(partial, file, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Memory still works. */ }
        }
    }

    /// <summary>Fixed help phrases, read by a background job with no page waiting.</summary>
    internal async Task<float[][]> PrepareAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        try { return await EncodeCoreAsync(texts, true, ct); }
        finally { Save(); }
    }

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
        finally
        {
            Interlocked.Decrement(ref warmers);
            Save();
        }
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
                if (cache.Count >= Capacity) cache.Clear();
                if (cache.TryAdd(entry.Key, vector)) Interlocked.Increment(ref unsaved);
            }
        }
        return vectors;
    }

    internal static double Similarity(float[] a, float[] b) =>
        Math.Clamp(a.Zip(b, (x, y) => (double)x * y).Sum(), -1, 1);
}
