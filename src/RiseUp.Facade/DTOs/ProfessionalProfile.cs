using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace RiseUp.Facade.Profiles;

public sealed class ProfessionalProfile
{
    public static readonly string[] Roles = ["Founder", "Co-founder", "CEO", "CTO", "COO", "CFO", "Other"];
    public static readonly string[] Platforms = ["LinkedIn", "Website", "GitHub", "Facebook", "X", "Other"];
    public static readonly string[] Outcomes = ["Running", "Sold", "Closed"];

    [MaxLength(120)] public string? Headline { get; set; }
    [MaxLength(80)] public string? City { get; set; }
    [MaxLength(600)] public string? Bio { get; set; }
    public string? FounderRole { get; set; }
    public string? Expertise { get; set; }
    public List<School> Education { get; set; } = [];
    public List<Job> Experience { get; set; } = [];
    public List<ProfileLink> Links { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public string[] Skills => (Expertise ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static ProfessionalProfile? Read(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<ProfessionalProfile>(json);

    public string? Validate(bool founder, int year)
    {
        if (Headline?.Length > 120 || City?.Length > 80 || Bio?.Length > 600) return "Check the length of your headline, city and bio.";
        if (FounderRole is not null && (!founder || !Roles.Contains(FounderRole))) return "Choose a listed founder role.";
        if (Skills.Length > 10 || Skills.Any(s => s.Length > 40)) return "Choose up to ten expertise tags of up to 40 characters each.";
        Education.RemoveAll(s => string.IsNullOrWhiteSpace(s.Institution) && string.IsNullOrWhiteSpace(s.Degree) && s.Year is null);
        Experience.RemoveAll(j => string.IsNullOrWhiteSpace(j.Company) && string.IsNullOrWhiteSpace(j.Title) && j.Start is null && j.End is null && !j.Founded && j.Outcome is null);
        Links.RemoveAll(l => string.IsNullOrWhiteSpace(l.Url) && string.IsNullOrWhiteSpace(l.Platform));
        if (Education.Count > 12 || Experience.Count > 20 || Links.Count > 10) return "Use up to 12 education entries, 20 experience entries and 10 links.";
        if (Education.Any(s => string.IsNullOrWhiteSpace(s.Institution) || s.Institution.Length > 120 || s.Degree?.Length > 120 || s.Year < 1900 || s.Year > year + 10))
            return "Enter an institution and check the degree and year.";
        if (Experience.Any(j => string.IsNullOrWhiteSpace(j.Company) || j.Company.Length > 120 || string.IsNullOrWhiteSpace(j.Title) || j.Title.Length > 120 ||
            j.Start is null or < 1900 || j.Start > year || j.End < j.Start || j.End > year || (j.Outcome is not null && (!j.Founded || !Outcomes.Contains(j.Outcome)))))
            return "Each job needs an organization, title and valid start year. Venture outcomes apply only to companies you founded.";
        if (Links.Any(l => !Platforms.Contains(l.Platform) || !SafeLink(l.Url))) return "Choose a platform and enter a full HTTP or HTTPS address for every link.";
        return null;
    }

    public static bool SafeLink(string? url) => url?.Length <= 200 && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == "https" || uri.Scheme == "http") && uri.UserInfo.Length == 0 && !string.IsNullOrEmpty(uri.Host);
}

public sealed class School
{
    public string? Institution { get; set; }
    public string? Degree { get; set; }
    public int? Year { get; set; }
}
public sealed class Job
{
    public string? Company { get; set; }
    public string? Title { get; set; }
    public int? Start { get; set; }
    public int? End { get; set; }
    public bool Founded { get; set; }
    public string? Outcome { get; set; }
}
public sealed class ProfileLink
{
    public string? Platform { get; set; }
    public string? Url { get; set; }
}
public sealed record TeamCard(string Name, string Role, string? Photo, ProfessionalProfile? Details, int? TeamAccountId = null, TeamListingControls? ListingControls = null, int? FounderStartupId = null);
public sealed record TeamListingControls(bool ShowOnStartupPage, bool IsPublic, string Status);
