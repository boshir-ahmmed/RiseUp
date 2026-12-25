using RiseUp.Entities.Common;

namespace RiseUp.Entities.Investors;

public sealed record PitchActivity(int Closed, int Decisions, double? MedianDays);

public class InvestorProfile : BaseEntity, IConcurrencyAware
{
    public int AccountId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Affiliation { get; set; } = string.Empty;
    public string InvestorType { get; set; } = string.Empty;
    public bool AffiliationVerified { get; set; }
    public bool AnyIndustry { get; set; }
    public bool AnyStage { get; set; }
    public DateTime? NoFeePledgeAcceptedAtUtc { get; set; }
    // Derived at read time so an expiry takes effect even before any scheduled job runs.
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool AffiliationUnavailable { get; set; }
    public bool HasCurrentAffiliation => AffiliationVerified && !AffiliationUnavailable;
    public bool CanAcceptPitches => HasCurrentAffiliation && NoFeePledgeAcceptedAtUtc.HasValue && !string.IsNullOrWhiteSpace(InvestorType)
        && (AnyIndustry || Industries.Any()) && (AnyStage || Stages.Any());
    public string PublicAffiliation => HasCurrentAffiliation ? Affiliation : string.Empty;
    public string Bio { get; set; } = string.Empty;
    /// <summary>Comma-separated industries (normalised table is a later migration).</summary>
    public string PreferredIndustries { get; set; } = string.Empty;
    public string PreferredStages { get; set; } = string.Empty;
    /// <summary>Restricted: visible to verified startups only (FR-039/040).</summary>
    public decimal TicketMinBdt { get; set; }
    public decimal TicketMaxBdt { get; set; }
    public string Location { get; set; } = string.Empty;
    public VerificationStatus VerificationStatus { get; set; }
    public DateTime? VerifiedUntilUtc { get; set; }
    public bool ReceivePitches { get; set; }
    public bool IsSuspended { get; set; }
    public bool IsDeleted { get; set; }
    public int ColorIndex { get; set; }
    public Guid Version { get; set; }

    public List<InvestorClaim> Claims { get; set; } = [];

    public bool IsActiveVerifiedAt(DateTime utcNow) => VerifiedUntilUtc > utcNow && VerificationStatus == VerificationStatus.Verified && !IsSuspended && !IsDeleted;
    public IEnumerable<string> Industries => PreferredIndustries.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public IEnumerable<FundingStage> Stages => PreferredStages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Enum.Parse<FundingStage>);
}

/// <summary>Prior-investment claim; unconfirmed claims must be labelled distinctly (FR-033).</summary>
public class InvestorClaim : BaseEntity
{
    public int InvestorId { get; set; }
    public string StartupName { get; set; } = string.Empty;
    public int Year { get; set; }
    public string Round { get; set; } = string.Empty;
    public DateTime? CompanyPublicationApprovedAtUtc { get; set; }
    public bool IsConfirmed { get; set; }
    public string? EvidenceReference { get; set; }
}
