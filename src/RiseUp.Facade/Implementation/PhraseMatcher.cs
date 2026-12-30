namespace RiseUp.Facade.Assistance;

/// <summary>
/// Compares spelling when no embedding model is running. Letter groups tolerate endings and small spelling differences,
/// and rare groups count more than common ones. It cannot recognize a synonym, so the model is preferred when present.
/// </summary>
internal sealed class PhraseMatcher
{
    private readonly Dictionary<string, double> weights;
    private readonly Dictionary<string, Dictionary<string, double>> phrases;

    internal PhraseMatcher(IEnumerable<string> examples)
    {
        var counted = examples.Distinct().ToDictionary(e => e, Count);
        weights = counted.Values.SelectMany(c => c.Keys).GroupBy(g => g)
            .ToDictionary(g => g.Key, g => Math.Log((counted.Count + 1d) / (g.Count() + 1)));
        phrases = counted.ToDictionary(c => c.Key, c => Normalize(c.Value));
    }

    internal double[] Compare(string question, IReadOnlyList<string> examples)
    {
        var query = Normalize(Count(question));
        return examples.Select(e => query.Sum(g => g.Value * phrases[e].GetValueOrDefault(g.Key))).ToArray();
    }

    private static Dictionary<string, int> Count(string text)
    {
        var groups = new Dictionary<string, int>();
        foreach (var word in AssistantFacade.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var marked = $"^{word}$";
            for (var i = 0; i <= Math.Max(0, marked.Length - 4); i++)
            {
                var group = marked.Substring(i, Math.Min(4, marked.Length - i));
                groups[group] = groups.GetValueOrDefault(group) + 1;
            }
        }
        return groups;
    }

    private Dictionary<string, double> Normalize(Dictionary<string, int> groups)
    {
        // An unknown group still lengthens the question, so one shared word cannot dominate an unfamiliar sentence.
        var unknown = Math.Log(phrases?.Count + 1d ?? 1);
        var values = groups.ToDictionary(g => g.Key, g => (1 + Math.Log(g.Value)) * weights.GetValueOrDefault(g.Key, unknown));
        var length = Math.Sqrt(values.Values.Sum(v => v * v));
        return length == 0 ? values : values.ToDictionary(v => v.Key, v => v.Value / length);
    }
}
