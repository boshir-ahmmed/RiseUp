using System.Security.Cryptography;
using System.Text;
using RiseUp.Entities.Common;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;

namespace RiseUp.Facade.Verification;

/// <summary>Versioned RiseUp evidence baseline, not a statutory compliance catalogue.
/// A reviewer must confirm jurisdiction, tax, representation and sector-specific applicability.</summary>
public static class BusinessChecklist
{
    public const int Version = 1;
    public static IReadOnlyList<BusinessDocumentType> Required(LegalStructure structure) => structure switch
    {
        LegalStructure.SoleProprietorship => [BusinessDocumentType.TradeLicence, BusinessDocumentType.TaxRegistration],
        LegalStructure.Partnership => [BusinessDocumentType.TradeLicence, BusinessDocumentType.TaxRegistration, BusinessDocumentType.PartnershipDeed],
        LegalStructure.OnePersonCompany => [BusinessDocumentType.TradeLicence, BusinessDocumentType.TaxRegistration, BusinessDocumentType.Incorporation, BusinessDocumentType.MemorandumArticles],
        LegalStructure.PrivateLimited or LegalStructure.PublicLimited => [BusinessDocumentType.TradeLicence, BusinessDocumentType.TaxRegistration, BusinessDocumentType.Incorporation, BusinessDocumentType.MemorandumArticles, BusinessDocumentType.ShareholderReturn],
        LegalStructure.ForeignEntity => [BusinessDocumentType.ForeignIncorporation, BusinessDocumentType.AuthorityToRepresent],
        _ => []
    };
    public static string Label(BusinessDocumentType type) => type switch
    {
        BusinessDocumentType.TradeLicence => "Trade licence",
        BusinessDocumentType.TaxRegistration => "Tax registration / e-TIN",
        BusinessDocumentType.PartnershipDeed => "Partnership deed",
        BusinessDocumentType.Incorporation => "RJSC registration",
        BusinessDocumentType.MemorandumArticles => "Company constitution",
        BusinessDocumentType.ShareholderReturn => "Ownership & authority",
        BusinessDocumentType.VatRegistration => "VAT registration / BIN",
        BusinessDocumentType.AuthorityToRepresent => "Authority to represent the business",
        BusinessDocumentType.ForeignIncorporation => "Home-country registration certificate",
        _ => "Additional evidence"
    };
    public static string LegalName(string name) => name.Trim().Normalize().ToUpperInvariant();
    public static string Fingerprint(Startup startup, IEnumerable<ProfileEvidence> records)
    {
        var requirements = records.Where(e => e.Required && e.LegalStructure == startup.LegalStructure)
            .OrderBy(e => e.Id).Select(e => $"{e.Id}:{(int)e.DocumentType}:{e.Label}");
        var input = string.Join('\n', new[] { Version.ToString(), startup.OwnerAccountId.ToString(), LegalName(startup.Name), ((int)startup.LegalStructure).ToString(), startup.Country.Trim().ToUpperInvariant(), startup.Industry.Trim().ToUpperInvariant() }.Concat(requirements));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }
    // Preserve the legacy upload policy. Form-based approvals end at the printed cutoff.
    public static DateTime ExpiryCutoff(ProfileEvidence item) =>
        item.ExpiresAtUtc!.Value.AddDays(item.ApprovedDetails is null ? 14 : 0);

    public static bool Counts(ProfileEvidence item, Startup startup, DateTime now) => item.AccountId == startup.OwnerAccountId && item.Approved && item.ApprovedAtUtc.HasValue &&
        item.LegalStructure == startup.LegalStructure && item.ApprovedLegalName == LegalName(startup.Name) &&
        (item.ExpiresAtUtc is null || now < ExpiryCutoff(item));
}
