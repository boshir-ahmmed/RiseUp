using RiseUp.Entities.Common;

namespace RiseUp.Entities.Connections;

public enum InvestmentDecision { Pending, Confirmed, Declined, Withdrawn }

/// <summary>One proposed cumulative investment balance. Published revisions remain available during corrections.</summary>
public class InvestmentRevision : BaseEntity, IConcurrencyAware
{
    public bool CompanyApprovedPublication { get; set; }
    public bool InvestorApprovedPublication { get; set; }
    public bool CompanyApprovedAmount { get; set; }
    public bool InvestorApprovedAmount { get; set; }
    public int ConnectionId { get; set; }
    public int PreviousRevisionId { get; set; }
    public long AmountPaisa { get; set; }
    public DateOnly AsOf { get; set; }
    public int ProposedByAccountId { get; set; }
    public int? DecidedByAccountId { get; set; }
    public InvestmentDecision Decision { get; set; }
    public int? EvidenceOpenedByAccountId { get; set; }
    public string? EvidenceKey { get; set; }
    public Guid Version { get; set; }
}

public sealed record PublishedInvestment(int StartupId, string StartupName, int InvestorId, string InvestorName,
    decimal? AmountBdt, DateOnly AsOf, bool DocumentReviewed, int SimulatedTransfers = 0,
    IReadOnlyList<SharedTransfer>? History = null)
{
    /// <summary>Public card details of both sides, as already shown in the directories.</summary>
    public int? InvestorPhotoId { get; init; }
    public string InvestorAffiliation { get; init; } = string.Empty;
    public int? StartupLogoId { get; init; }
    public string StartupIndustry { get; init; } = string.Empty;
}

public sealed record SharedTransfer(DateOnly ValueDate, decimal? AmountBdt);
