using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed class AssistantFacade(ILogger<AssistantFacade> log, IGuideModel? model = null) : IAssistantFacade
{
    private static readonly Regex Words = new(@"[^\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant);
    internal static string Clean(string value) => Words.Replace(value.ToLowerInvariant(), " ").Trim();
    private static bool Has(string input, string terms) =>
        terms.Split('|').Any(term => (" " + input + " ").Contains(" " + term + " ", StringComparison.Ordinal));

    private static string Language(string text, string? prior)
    {
        if (Has(text, "in english|english e|ইংরেজিতে")) return "en";
        if (Has(text, "banglish|বাংলিশে")) return "bn-Latn";
        if (Has(text, "in bangla|banglay|bangla te") || text.Any(IsBangla)) return "bn";
        if (Has(text, "ami|amar|amake|kivabe|kibhabe|kemon|ki|koi|kothay|kothai|korbo|korben|chai|dekhbo|pabo|dibo|pathabo|khujbo|lagbe|den|koren|ache|korte|jabo|er|ta|koto|karon|keno|kore|eta|somporke|shomporke|somproke|niye|bolo|bolen|janate|tarpor|erpor|dhonnobad|salam|shuru|suru|parbo|hocche|hobe|bujhiye|dao|dorkar|koyjon|apni|apnar|amra|amader|amr|tumi|keu|keno|kon|kothai|kobe|theke|kintu|jonno|shathe|sathe|taka|lage|dile|dilam|diyechi|korchi|korsi|korche|korte|korun|kora|kivave|khulbo|khulte|bodlabo|bodlate|likhbo|dekhte|dekhabo|nai|nei|ashe|asche|ashbe|pai|paini|pacchi|pachhi|parchi|jay|jabe|ajke|ajker|ekjon|ekta|bhalo|valo|bole|bolte|pathate|pathano|pathanor|debo|dibe|deya|bondho|chalu|notun"))
            return "bn-Latn";
        if (Has(text, "hello|hi|hey|what|which|why|where|how|when|can|my|i|the|is|do|please|thanks|tell me|thank you")) return "en";
        return prior is "bn" or "bn-Latn" ? prior : "en";
    }

    // Bangla adds endings to the word itself, so a Bangla keyword may be followed by more letters.
    private static bool Mentions(string text, string keyword) => keyword.Any(IsBangla)
        ? (" " + text).Contains(" " + keyword, StringComparison.Ordinal)
        : Has(text, keyword);
    private static bool IsBangla(char c) => c is >= '\u0980' and <= '\u09ff';
    private static int Length(string text) => text.Split(' ').Length;

    /// <summary>Longest matching keyword of a topic, counted in words. Zero when none appears.</summary>
    private static int Strength(string text, GuideTopic topic) =>
        // "help" or "support" inside a longer sentence says nothing about what the member needs.
        topic.Id == "tools" && Length(text) > 4 ? 0
            : topic.Keywords.Split('|').Where(k => Mentions(text, k)).Select(Length).DefaultIfEmpty().Max();

    // These words appear in questions about everything, so on their own they do not favor a guide over its meaning.
    private static readonly HashSet<string> Common = [.. "startup|startups|investor|investors|pitch|pitches|post|posts|request|requests|business|account|স্টার্টআপ|বিনিয়োগকারী|ইনভেস্টর|পিচ|পোস্ট|ব্যবসা|অ্যাকাউন্ট".Split('|')];
    private static double Bonus(string text, GuideTopic topic, double word, double phrase) => Strength(text, topic) switch
    {
        0 => 0,
        1 => topic.Keywords.Split('|').Any(k => !k.Contains(' ') && !Common.Contains(k) && Mentions(text, k)) ? word : 0,
        _ => phrase
    };

    private static GuideTopic? Match(string text, GuideTopic[] catalog) =>
        catalog.Select(t => (Topic: t, Words: Strength(text, t))).Where(m => m.Words > 0)
            .OrderByDescending(m => Math.Min(m.Words, 3))
            .ThenBy(m => m.Topic.Id == "tools")
            .Select(m => m.Topic).FirstOrDefault();

    public async Task PrepareAsync(CancellationToken ct)
    {
        if (model == null) return;
        await model.PrepareAsync(GuideCatalog.Examples.Values.SelectMany(x => x).ToArray(), ct);
        await model.ChooseAsync("Where is my wallet?", ["Open Wallet to see your balance."], ct);
    }

    private static readonly PhraseMatcher Spelling = new(GuideCatalog.Examples.Values.SelectMany(x => x));

    private sealed record Candidate(GuideTopic? Topic, double Score);

    /// <summary>Meaning is false when only spelling could be compared, because no model is running or it is still loading.</summary>
    private sealed record Ranking(Candidate[] Guides, bool Meaning)
    {
        internal Candidate Best => Guides[0];
        internal bool Clear => Best.Topic != null && Best.Score >= (Meaning ? .58 : .3);
        // Close to an off-topic example, or close to nothing at all. Spelling alone cannot show the second case.
        internal bool Unrelated => Best.Topic == null ? Meaning || Best.Score >= .3 : Meaning && Best.Score < .5;
    }

    /// <summary>
    /// Compare the question with example phrasings of every guide this person may open, best first. An exact keyword adds a
    /// little weight. A null topic stands for questions that are not about RiseUp.
    /// </summary>
    private async Task<Ranking> RankAsync(string question, string text, GuideTopic[] guides, bool quick, CancellationToken ct)
    {
        var examples = guides.Select(g => g.Id).Append(GuideCatalog.OffTopic).Where(GuideCatalog.Examples.ContainsKey)
            .SelectMany(id => GuideCatalog.Examples[id].Select(phrase => (Id: id, Phrase: phrase))).ToArray();
        var phrases = examples.Select(e => e.Phrase).ToArray();
        Ranking Rank(IReadOnlyList<double> scores, bool meaning) => new(examples.Zip(scores).GroupBy(x => x.First.Id).Select(g =>
        {
            var topic = guides.FirstOrDefault(t => t.Id == g.Key);
            var bonus = topic == null ? 0 : meaning ? Bonus(text, topic, .04, .1) : Bonus(text, topic, .2, .3);
            return new Candidate(topic, g.Max(x => x.Second) + bonus);
        }).OrderByDescending(c => c.Score).ToArray(), meaning);
        if (model == null || text.Length < 4 || (quick && !model.Ready)) return Rank(Spelling.Compare(question, phrases), false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(quick ? 3 : 18));
        try
        {
            var scores = await model.CompareAsync(question, phrases, deadline.Token);
            if (scores.Count != phrases.Length) throw new InvalidDataException("Unexpected comparison.");
            return Rank(scores, true);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Guide retrieval unavailable ({Type})", e.GetType().Name);
            return Rank(Spelling.Compare(question, phrases), false);
        }
    }

    public async Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic,
        string? page, string? language, bool quick, CancellationToken ct, bool choose = false)
    {
        ct.ThrowIfCancellationRequested();
        var text = Clean(question);
        var locale = Language(text, language);
        string Local(string en, string bn, string latin) => locale switch { "bn" => bn, "bn-Latn" => latin, _ => en };
        var about = Local("What is RiseUp?", "রাইজআপ কী?", "RiseUp somporke bolo");
        var catalog = GuideCatalog.For(actor, checks).ToArray();
        var start = catalog.Single(t => t.Id == "start");
        var overview = GuideCatalog.Overview(start);
        var previous = topic == "overview" ? overview : catalog.FirstOrDefault(t => t.Id == topic && t.Id != "tools");
        var current = catalog.FirstOrDefault(t => t.Id is not ("start" or "trade" or "rjsc") && t.Links.Any(l => l.Href == page));
        var context = previous ?? current;
        if (text is "hello" or "hi" or "hey" or "hello riseup" or "hi riseup" or "হ্যালো" or "হাই" or "সালাম" or "salam" or "assalamu alaikum" or "আসসালামু আলাইকুম")
        {
            var hello = locale switch
            {
                "bn" => "হ্যালো! আমি RiseUp-এর সহায়ক। কী করতে চান?",
                "bn-Latn" => "Salam! Ami RiseUp er guide. Apni ki korte chan?",
                _ => "Hi! I’m your RiseUp guide. What would you like to do?"
            };
            return new(hello, "start", start.Links, false, false, locale, Suggestion: about);
        }
        if (text is "thanks" or "thank you" or "thanks a lot" or "ধন্যবাদ" or "dhonnobad")
            return new(locale switch { "bn" => "স্বাগতম! আর কিছু জানতে চান?", "bn-Latn" => "Shagotom! Ar kichu jante chan?", _ => "You’re welcome! Anything else I can help with?" },
                previous?.Id ?? "start", [], false, false, locale);

        var entry = Match(text, catalog);
        var next = Has(text, "next|then|after that|tarpor|erpor|তারপর|এরপর|পরের ধাপ");
        var follow = next || Has(text, "it|there|that|more|link|details|explain|eta|kothay|kivabe|kibhabe|lagbe|কোথায়|এটা|সেটা|লিংক|কীভাবে|লাগবে|in english|in bangla|banglish|বাংলায়")
            || text is "how" or "why" or "where" or "how much" or "koto" or "কত" or "why not" or "keno" or "কেন";
        if (entry == null && (text is "riseup" or "rise up" or "রাইজআপ" ||
            Has(text, "about riseup|about rise up|what is riseup|what is rise up|how does riseup work|riseup ki|riseup somporke|riseup shomporke|riseup er somporke|riseup niye|riseup somproke|রাইজআপ কী|রাইজআপ কি|রাইজআপ সম্পর্কে|রাইজআপের সম্পর্কে|riseup সম্পর্কে|riseup কী|what can you do|who are you|তুমি কে|tumi ke")))
            entry = overview;
        if (context?.Id == "team" && entry == null && Has(text, "how many|koyjon|কতজন"))
            entry = context;
        if ((context?.Id == "team" || entry?.Id == "team") && Has(text, "group access|assigned groups|can they see|can they read|group dekhte|গ্রুপ"))
            entry = catalog.Single(t => t.Id == "team") with
            {
                English = "Members can read the full history of their assigned conversations. For limited access, choose Selected groups only. Both All options include future groups.",
                Bangla = "সদস্যরা নির্ধারিত গ্রুপের পুরোনো বার্তাও পড়তে পারবেন। সীমিত অনুমতির জন্য Selected groups only বেছে নিন। All দিয়ে শুরু হওয়া দুটি অপশনেই ভবিষ্যতের গ্রুপ অন্তর্ভুক্ত।",
                Banglish = "Member ra assigned group er ager message o porte parbe. Access kom rakhte Selected groups only bachun. Duita All option ei future group include hoy."
            };
        if (context?.Id is ("business" or "trade" or "rjsc") && entry?.Id == "library"
            && Has(text, "need|required|lagbe|কি|লাগবে")) entry = context;
        // "How much?" continues the open topic. A full sentence is read on its own first.
        var continued = entry == null && follow && context != null && (next || Length(text) <= 4);
        if (continued) entry = next ? GuideCatalog.Next(context!, start) : context;
        var special = continued || entry?.Id == "overview" || (entry != null && !catalog.Contains(entry));
        var ranked = special ? null : await RankAsync(question, text, [.. catalog, overview], quick, ct);
        var unrelated = false;
        var chosen = false;
        if (ranked != null)
        {
            unrelated = ranked.Unrelated;
            if (ranked.Clear || unrelated || (ranked.Meaning && Length(text) > 3)) entry = ranked.Clear ? ranked.Best.Topic : null;
            else if (entry == null && follow) entry = context;
            if (choose && !quick && model != null)
            {
                // The larger model picks from the closest guides. It returns a number, so it cannot invent an answer.
                var options = ranked.Guides.Where(c => c.Topic != null).Take(6).Select(c => c.Topic!).ToArray();
                try
                {
                    var pick = await model.ChooseAsync(question, options.Select(o => o.English).ToArray(), ct);
                    if (pick is int i && i >= 0 && i < options.Length) (entry, chosen, unrelated) = (options[i], true, false);
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning("Local guide unavailable ({Type})", e.GetType().Name);
                }
            }
        }

        var blocked = Has(text, "cannot|can t|unable|stuck|blocked|won t|not working|keno|hocche na|parchi na|পারছি না|হচ্ছে না");
        if (actor.IsInvestor && entry?.Id == "requests" && Has(text, "receive|receiving|getting|intake|pachhi na|পাচ্ছি না"))
            entry = catalog.Single(t => t.Id == "intake");
        var pitchHelp = entry?.Id == "intake" || (entry?.Id == "pitch" && blocked);
        if (pitchHelp) entry = GuideCatalog.PitchHelp(entry!, checks);

        if (entry == null && unrelated)
            return new(Local("I can only help with using RiseUp, such as verification, pitches, credits, messages and your profile. What would you like to do here?",
                "আমি শুধু RiseUp ব্যবহারে সাহায্য করতে পারি, যেমন যাচাই, পিচ, ক্রেডিট, মেসেজ বা প্রোফাইল। এখানে কী করতে চান?",
                "Ami shudhu RiseUp use korte help korte pari, jemon verification, pitch, credit, message ba profile. Ekhane ki korte chan?"),
                "clarify", [], false, false, locale, Suggestion: about);
        // The example questions were still loading, so the page asks again to replace a spelling guess with a real comparison.
        var recheck = quick && model != null && ranked?.Meaning == false && Length(text) > 2;
        if (entry == null)
        {
            var canChoose = model != null && text.Length >= 4 && !choose;
            var clarify = locale switch
            {
                "bn" => "আপনার প্রশ্নটা একটু বিস্তারিত বলবেন? কী করতে চাইছেন বা কোন ধাপে আটকে গেছেন?",
                "bn-Latn" => "Ektu bistarito bolben? Ki korte chachhen, ba kon step e atke gechen?",
                _ => "Could you tell me a little more? What are you trying to do, and where did you get stuck?"
            };
            return new(clarify, "clarify", [], false, canChoose, locale, recheck, about);
        }

        var guide = entry.In(locale);
        // A second look helps a real question, not a follow-up or a guide that already depends on the account's state.
        var canChooseAgain = model != null && !special && !pitchHelp && !choose && Length(text) > 2;
        var suggestion = pitchHelp ? null : entry.Id switch
        {
            "overview" => Local("Where should I start?", "কীভাবে শুরু করব?", "Kivabe shuru korbo?"),
            "team" when !Has(text, "group access|group dekhte|গ্রুপ") =>
                Local("How does group access work?", "কারা গ্রুপ দেখতে পারবেন?", "Kara group dekhte parbe?"),
            "pitch" or "business" or "trade" or "rjsc" when !next => Local("What happens next?", "এরপর কী হবে?", "Tarpor ki hobe?"),
            _ => null
        };
        return new(guide, entry.Id, entry.Links, chosen, canChooseAgain, locale, recheck, suggestion);
    }
}
