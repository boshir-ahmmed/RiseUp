using System.Globalization;
using System.Text.Json;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Media;

namespace RiseUp.Facade.Verification;

public sealed record BusinessField(string Key, string Label, string Type = "text", int Limit = 150);
public sealed record BusinessForm(string Source, string Document, params BusinessField[] Fields);
public sealed record BusinessEntry(Guid Version, Dictionary<string, string> Fields, bool Draft, UploadedFile? File = null);
public sealed record BusinessReview(Guid Version, BusinessDecision Decision, string Note, string? Source,
    bool NameMatches, string[] Matches, DateOnly? Expires = null);

public static class BusinessForms
{
    private static readonly BusinessField Name = new("name", "Registered business name");
    private static readonly BusinessField Number = new("registration", "Registration number");
    private static readonly BusinessField Address = new("address", "Registered address", Limit: 300);
    private static readonly BusinessField Representative = new("representative", "Representative’s full name");
    private static readonly BusinessField Authority = new("authority", "Basis of signing authority");
    private static readonly BusinessField Date = new("date", "Registration date", "date");

    public static BusinessForm Get(BusinessDocumentType type) => type switch
    {
        BusinessDocumentType.TradeLicence => new("Issuing city corporation, municipality or union parishad",
            "Current trade licence", new("licence", "Trade licence number"), new("issuer", "Issuing authority"),
            Name, new("holder", "Licence holder"), new("activity", "Business activity"), Address,
            new("date", "Issue date", "date"), new("expiry", "Valid through", "date")),
        BusinessDocumentType.Incorporation => new("RJSC incorporation record", "Certificate of incorporation",
            Number, Name, new("type", "Company type"), new("date", "Incorporation date", "date"), Address),
        BusinessDocumentType.ShareholderReturn => new("Current shareholder return, director record and signing mandate",
            "Shareholder record or signed board authorization", Representative, Name, Number, new("role", "Position"),
            new("share", "Shareholding (%)", "number"), new("date", "Appointment date", "date"), Authority),
        BusinessDocumentType.TaxRegistration => new("National Board of Revenue taxpayer record", "e-TIN certificate",
            new("tin", "12-digit e-TIN", Limit: 12), new("taxpayer", "Taxpayer name"), new("type", "Taxpayer type"),
            new("zone", "Tax zone"), new("circle", "Tax circle"), Address),
        BusinessDocumentType.VatRegistration => new("National Board of Revenue VAT registration", "VAT registration certificate",
            new("bin", "Business identification number (BIN)", Limit: 14), Name, new("type", "Registration type"),
            Date, new("office", "Commissionerate"), Address),
        BusinessDocumentType.MemorandumArticles => new("RJSC company filings", "Memorandum and articles of association",
            Name, Number, new("reference", "Filing reference"), new("date", "Filing date", "date"), new("type", "Filing type")),
        BusinessDocumentType.PartnershipDeed => new("Partnership deed and applicable register", "Signed partnership deed",
            Name, new("reference", "Deed reference"), new("date", "Execution date", "date"), Representative, Authority),
        BusinessDocumentType.ForeignIncorporation => new("Home-country register", "Home-country registration certificate",
            Name, Number, new("jurisdiction", "Country of registration"), new("issuer", "Registering authority"), Date, Address),
        BusinessDocumentType.AuthorityToRepresent => new("Company authorization record", "Signed authorization",
            Name, Representative, new("role", "Position"), Authority, new("date", "Effective date", "date")),
        _ => new("Issuing authority", "Supporting record requested by reviewer", Name,
            new("issuer", "Issuing authority"), new("reference", "Record reference"), new("date", "Issue date", "date"))
    };

    internal static Dictionary<string, string> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

    public static bool IsSubmitted(ProfileEvidence row) => row.AwaitingReview &&
        (row.SubmittedDetails != null || row.ReferenceUrl != null || row.StorageKey != null);

    public static string Status(ProfileEvidence row, DateTime now) =>
        IsSubmitted(row) ? "In review" :
        row.Decision == BusinessDecision.Proof ? "Proof needed" :
        row.Decision == BusinessDecision.Changes ? "Needs changes" :
        row.Decision == BusinessDecision.Declined ? "Declined" :
        row.DraftDetails != null ? "Draft saved" :
        row.Approved && row.ExpiresAtUtc <= now ? "Renewal due" :
        row.Approved && row.ApprovedLegalName != null ? "Verified" :
        row.ReviewedAtUtc.HasValue ? "Recheck required" : "Not submitted";

    internal static string? Validate(BusinessForm form, Dictionary<string, string> fields, DateOnly today, bool draft)
    {
        if (fields.Keys.Except(form.Fields.Select(f => f.Key), StringComparer.Ordinal).Any())
            return "Unexpected field. Refresh the form and try again.";
        foreach (var f in form.Fields)
        {
            var value = fields.GetValueOrDefault(f.Key)?.Trim() ?? "";
            if (value.Length > f.Limit || value.Any(char.IsControl)) return $"Check the length and format of {f.Label}.";
            fields[f.Key] = value;
            if (draft) continue;
            if (value.Length == 0) return $"Enter {f.Label}.";
            if (f.Type == "date" && (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || date.Year is < 1800 or > 2100 || (f.Key == "expiry" ? date < today : date > today)))
                return f.Key == "expiry" ? "Enter a current valid-through date." : $"Enter a valid {f.Label} no later than today.";
            if (f.Key == "share" && (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var share) || share is < 0 or > 100))
                return "Shareholding must be between 0 and 100 percent.";
            if (f.Key == "tin" && (value.Length != 12 || !value.All(char.IsAsciiDigit))) return "Enter a 12-digit e-TIN.";
            if (f.Key == "bin" && !System.Text.RegularExpressions.Regex.IsMatch(value, "^[0-9]{9}(-?[0-9]{4})?$"))
                return "Enter a 9 or 13 digit BIN. A hyphen is allowed after the first nine digits.";
        }
        return null;
    }
}

public sealed record BusinessCase(string Company, string Country, string Industry, bool Reviewer,
    ProfileEvidence Item, IReadOnlyList<ProfileEvidence> Checks, BusinessVerification Status, string ScopeFingerprint, Dictionary<string, string> Values);
