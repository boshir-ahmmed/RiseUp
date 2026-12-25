using RiseUp.Entities.Common;

namespace RiseUp.Entities.Verification;

public class ProfileEvidence : BaseEntity, IConcurrencyAware
{
    public int? TeamAccountId { get; set; }
    public int? AccountId { get; set; }
    public int? StartupId { get; set; }
    public int? InvestorId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? ReferenceUrl { get; set; }
    public string? StorageKey { get; set; }
    public string? FileName { get; set; }
    public LegalStructure LegalStructure { get; set; }
    public BusinessDocumentType DocumentType { get; set; }
    public string? ApprovedLegalName { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? RegistrySource { get; set; }
    public bool Required { get; set; }
    public bool AwaitingReview { get; set; } = true;
    public string? ApprovedStorageKey { get; set; }
    public string? ApprovedReferenceUrl { get; set; }
    public bool Approved { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public int? OpenedByAccountId { get; set; }
    public int? ReviewerAccountId { get; set; }
    public string? ReviewNote { get; set; }
    // Private field snapshots. Editing a renewal must never overwrite the reviewed record.
    public string? DraftDetails { get; set; }
    public string? SubmittedDetails { get; set; }
    public string? ApprovedDetails { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public BusinessDecision Decision { get; set; }
    public ProfileEvidence ForReview()
    {
        var copy = (ProfileEvidence)MemberwiseClone();
        copy.DraftDetails = null;
        return copy;
    }

    public Guid Version { get; set; }
}
