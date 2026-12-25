using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

public sealed class AssistantFacade(ILogger<AssistantFacade> log, IGuideModel? model = null) : IAssistantFacade
{
    private static readonly Regex Words = new(@"[^\p{L}\p{M}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex Untrusted = new(@"[<>/\\@]|(?:www\.|\w\.\w)|:\s*//|\bUNKNOWN\b", RegexOptions.IgnoreCase);
    private static string Clean(string value) => Words.Replace(value.ToLowerInvariant(), " ").Trim();
    private static bool Has(string input, string terms) =>
        terms.Split('|').Any(term => (" " + input + " ").Contains(" " + term + " ", StringComparison.Ordinal));

    private static string Language(string text, string? prior)
    {
        if (Has(text, "in english|english e|ইংরেজিতে")) return "en";
        if (Has(text, "banglish|বাংলিশে")) return "bn-Latn";
        if (Has(text, "in bangla|banglay|bangla te") || text.Any(c => c is >= 'ঀ' and <= '৿')) return "bn";
        if (Has(text, "ami|amar|amake|kivabe|kibhabe|kemon|ki|koi|kothay|kothai|korbo|korben|chai|dekhbo|pabo|dibo|pathabo|khujbo|lagbe|den|koren|ache|korte|jabo|er|ta|koto|karon|keno|kore|eta|somporke|shomporke|somproke|niye|bolo|bolen|janate|tarpor|erpor|dhonnobad|salam|shuru|suru|parbo|hocche|hobe|bujhiye|dao|dorkar|koyjon"))
            return "bn-Latn";
        if (Has(text, "hello|hi|hey|what|which|why|where|how|when|can|my|i|the|is|do|please|thanks|tell me|thank you")) return "en";
        return prior is "bn" or "bn-Latn" ? prior : "en";
    }

    private static GuideTopic? Match(string text, GuideTopic[] catalog) =>
        catalog.SelectMany(t => t.Keywords.Split('|').Where(k => Has(text, k)).Select(k => (Topic: t, Phrase: k.Contains(' '))))
            .OrderByDescending(m => m.Phrase)
            .ThenBy(m => m.Topic.Id == "tools")
            .Select(m => m.Topic).FirstOrDefault();

    public async Task<GuideReply> AskAsync(Actor actor, WorkspaceChecks checks, string question, string? topic,
        string? page, string? language, bool quick, CancellationToken ct)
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
        if (entry == null && follow && context != null)
            entry = next ? GuideCatalog.Next(context, start) : context;

        var blocked = Has(text, "cannot|can t|unable|stuck|blocked|won t|not working|keno|hocche na|parchi na|পারছি না|হচ্ছে না");
        if (actor.IsInvestor && entry?.Id == "requests" && Has(text, "receive|receiving|getting|intake|pachhi na|পাচ্ছি না"))
            entry = catalog.Single(t => t.Id == "intake");
        var pitchHelp = entry?.Id == "intake" || (entry?.Id == "pitch" && blocked);
        if (pitchHelp) entry = GuideCatalog.PitchHelp(entry!, checks);

        var search = entry == null && text.Length >= 4 && model != null;
        if (search && !quick)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(18));
            try
            {
                var result = await model!.FindAsync(question, catalog.Select(t => t.English).ToArray(), deadline.Token);
                if (result is int i && i >= 0 && i < catalog.Length) entry = catalog[i];
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Guide retrieval unavailable ({Type})", e.GetType().Name);
            }
        }
        if (entry == null)
        {
            var clarify = locale switch
            {
                "bn" => "আপনার প্রশ্নটা একটু বিস্তারিত বলবেন? কী করতে চাইছেন বা কোন ধাপে আটকে গেছেন?",
                "bn-Latn" => "Ektu bistarito bolben? Ki korte chachhen, ba kon step e atke gechen?",
                _ => "Could you tell me a little more? What are you trying to do, and where did you get stuck?"
            };
            return new(clarify, "clarify", [], false, search, locale, quick && search, about);
        }

        var guide = entry.In(locale);
        var canExplain = model != null && entry.Id != "tools";
        var automatic = canExplain && entry.Id != "overview" &&
            (Has(text, "why|explain|compare|difference|suggest|recommend|trouble|cannot|can t|unable|stuck|blocked|should|what if|what happens|how does|details|more|keno|bujhiye|hocche na|parchi na|কেন|পারছি না|বিস্তারিত|বুঝিয়ে")
                || (text.Split(' ').Length >= 5 && !Has(text, "where|kothay|কোথায়")));
        var suggestion = pitchHelp ? null : entry.Id switch
        {
            "overview" => Local("Where should I start?", "কীভাবে শুরু করব?", "Kivabe shuru korbo?"),
            "team" when !Has(text, "group access|group dekhte|গ্রুপ") =>
                Local("How does group access work?", "কারা গ্রুপ দেখতে পারবেন?", "Kara group dekhte parbe?"),
            "pitch" or "business" or "trade" or "rjsc" when !next => Local("What happens next?", "এরপর কী হবে?", "Tarpor ki hobe?"),
            _ => null
        };
        var reply = new GuideReply(guide, entry.Id, entry.Links, false, canExplain, locale, quick && automatic, suggestion);
        if (quick || !canExplain) return reply;
        try
        {
            var requested = locale switch { "bn" => "Bengali in Bengali script", "bn-Latn" => "Banglish (Bengali in Latin letters only)", _ => "English" };
            // Rebuild context from this actor's approved catalog. Never trust chat history or user-supplied URLs.
            var facts = guide;
            if (!next && !pitchHelp && entry.Id is ("business" or "trade" or "rjsc" or "team" or "pitch"))
                facts += "\nAfterwards: " + GuideCatalog.Next(entry, start).In(locale);
            if (context != null && context.Id != entry.Id && follow) facts += "\nPrevious topic: " + context.In(locale);
            var answer = await model!.ExplainAsync(question, requested, facts, ct);
            if (answer is { Length: > 1 and <= 900 } && !Untrusted.IsMatch(answer)
                && (locale == "bn") == answer.Any(c => c is >= 'ঀ' and <= '৿'))
                return reply with { Answer = answer, Generated = true };
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Local guide unavailable ({Type})", e.GetType().Name);
        }
        return reply;
    }
}
