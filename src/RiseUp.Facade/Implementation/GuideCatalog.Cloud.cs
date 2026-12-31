using System.Globalization;
using System.Text.RegularExpressions;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

/// <summary>What the cloud writer may read, and the checks its answer must pass before anyone sees it.</summary>
internal static partial class GuideCatalog
{
    internal const string GroupAccess = "Members can read the full history of their assigned conversations. For limited access, choose Selected groups only. Both All options include future groups.";

    // From How it works and FAQ. Update both together.
    private const string Background = """
        RiseUp connects startup founders and investors in Bangladesh. Founders share progress and send pitches. Investors discover startups, review pitches and start conversations.
        Only one pitch or invitation can be pending between a startup and an investor at a time. Accepting it creates one connection and one private group chat. A connection cannot be closed, but the chat can be muted or the other side blocked.
        A pitch uses welcome credits first. If delivery fails or the safety check rejects it, the credit is kept. Purchased credits also pay for promoting posts. Investor invitations reset at midnight Dhaka time and unused ones do not carry over.
        Answers in Ask RiseUp are written by Claude, a cloud AI from Anthropic. It receives the question, the recent chat in this window, the person's role and a few account figures. It does not receive names, private messages or documents. If it is unavailable, RiseUp shows its own prepared guide.
        """;

    internal static IEnumerable<GuideSource> Sources(Actor a, GuideTopic[] catalog)
    {
        yield return new("overview", Background);
        var start = catalog.Single(t => t.Id == "start");
        foreach (var topic in catalog.Where(t => t.Id != "tools"))
        {
            var next = Next(topic, start, catalog);
            var text = topic.English;
            if (topic.Links.Length > 0) text = $"Buttons: {string.Join(", ", topic.Links.Select(l => l.Label))}. {text}";
            if (next.Id == topic.Id && next.English != topic.English) text += $" Afterwards: {next.English}";
            else if (next.Id != topic.Id) text += $" The next step is guide {next.Id}.";
            if (topic.Id == "team") text += " " + GroupAccess;
            yield return new(topic.Id, text);
        }
    }

    /// <summary>Statuses and counts only. No name, contact detail, message or document.</summary>
    internal static IEnumerable<string> Facts(Actor a, ShellDto shell, GuideTopic[] catalog)
    {
        var checks = shell.Checks;
        yield return a switch
        {
            { IsFounder: true } => "Role: startup founder.",
            { IsInvestor: true } => "Role: investor.",
            { IsTeamMember: true } => "Role: team member of a startup, not its owner.",
            { IsAuthenticated: true } => "Role: RiseUp staff.",
            _ => "Role: visitor who is not signed in."
        };
        if (!a.IsAuthenticated) yield break;
        if (a.IsFounder || a.IsInvestor) yield return $"Identity check: {checks.Identity}.";
        if (a.IsFounder)
        {
            yield return $"Startup page: {(checks.Published ? "published" : "not published yet")}.";
            yield return $"Phone number: {(checks.PhoneVerified ? "verified" : "not verified")}.";
            if (checks.Identity != VerificationStatus.Verified || !checks.Published)
                yield return $"Cannot send a pitch yet. {PitchHelp(catalog.Single(t => t.Id == "pitch"), checks).English}";
        }
        if (a.IsInvestor)
        {
            yield return $"Affiliation: {(checks.AffiliationVerified ? "approved" : "not approved")}.";
            yield return $"Receiving pitches now: {PitchHelp(catalog.Single(t => t.Id == "intake"), checks).English}";
        }
        if (a.IsTeamMember) yield return $"Team identity check: {(checks.TeamIdentityVerified ? "approved" : "not approved")}.";
        foreach (var stat in shell.Stats) yield return $"{stat.Label}: {stat.Value}.";
        if (a.IsFounder) yield return $"Invitations waiting for an answer: {shell.PendingBadge}.";
        yield return $"Unread messages: {shell.UnreadMessages}. Unread alerts: {shell.UnreadNotifications}.";
    }

    /// <summary>
    /// A written answer must be in the right language, contain no address or markup, and use only numbers that appear in what the
    /// model was given. Fees, limits and deadlines are where an invented detail would hurt most.
    /// </summary>
    internal static bool Trustworthy(string answer, GuideQuestion asked)
    {
        if (answer.Length is 0 or > 2000 || Markup().IsMatch(answer)) return false;
        var letters = answer.Count(c => char.IsLetter(c));
        var bangla = answer.Count(c => c is >= '\u0980' and <= '\u09ff' && char.IsLetter(c));
        if (letters == 0 || (asked.Bangla ? bangla * 10 < letters * 3 : bangla * 10 > letters * 3)) return false;
        var given = asked.Guides.Select(g => g.Text).Concat(asked.Facts).Append(asked.Question)
            .Concat(asked.History.SelectMany(h => new[] { h.Question, h.Answer })).ToArray();
        var known = given.SelectMany(Numbers).ToHashSet();
        foreach (var text in given)
            foreach (Match word in NumberWord().Matches(text))
                known.Add((Array.IndexOf(Words, word.Value.ToLowerInvariant()) + 1).ToString(CultureInfo.InvariantCulture));
        return Numbers(ListMarker().Replace(answer, "")).All(known.Contains);
    }

    private static readonly string[] Words = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    private static IEnumerable<string> Numbers(string text) => Number().Matches(text).Select(m =>
        string.Concat(m.Value.Where(c => c != ',').Select(c => char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c)));

    [GeneratedRegex(@"\d[\d,]*(?:\.\d+)?(?<!,)")]
    private static partial Regex Number();
    [GeneratedRegex(@"(?m)^\s*\d{1,2}[.)।]\s")]
    private static partial Regex ListMarker();
    [GeneratedRegex(@"\b(one|two|three|four|five|six|seven|eight|nine|ten)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();
    [GeneratedRegex(@"https?:|www\.|[<>]|\]\(|\*\*|^#", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Markup();
}
