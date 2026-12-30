using RiseUp.Entities.Common;

namespace RiseUp.Entities.Connections;

// Simulation only. No relationship to wallet orders or published InvestmentRevisions.
public enum FundingStatus
{
    Terms, Choose, GatewayPending, GatewayFailed, TestValidated, BankProof, Deposit,
    Review, CorrectInvestor, CorrectFounder, Hold, InvestorTotal, FounderTotal, Confirmed, Closed, Disputed, Reversed, Refunded, Appealed
}

public sealed class FundingCase : BaseEntity, IConcurrencyAware
{
    public DateTime? DueUtc() => Stage switch
    {
        FundingStatus.GatewayPending => (UpdatedAtUtc ?? CreatedAtUtc).AddHours(24),
        FundingStatus.Deposit or FundingStatus.Review => (UpdatedAtUtc ?? CreatedAtUtc).AddDays(3),
        FundingStatus.Hold or FundingStatus.Disputed or FundingStatus.Appealed when ReviewerId.HasValue =>
            (UpdatedAtUtc ?? CreatedAtUtc).AddDays(3),
        FundingStatus.Hold or FundingStatus.Disputed or FundingStatus.Appealed => null,
        _ when Active => (UpdatedAtUtc ?? CreatedAtUtc).AddDays(7),
        _ => null
    };
    public const string ReferenceMismatch = "Bank references differ. Recheck your own entry or ask Finance for help.";
    public const string ConfirmedAction = "Both parties confirmed the demo investment";
    public const string Upheld = "Finance upheld the confirmed transfer";
    public bool GatewayFlag => Attempts.Any(x => x.Status == AttemptStatus.Review);
    public bool BeforeTransfer => Stage is FundingStatus.Terms or FundingStatus.Choose or FundingStatus.GatewayFailed or FundingStatus.BankProof;
    public const string PartialRefund = "Simulated partial refund recorded";
    public const string GatewayReviewed = "Finance reviewed gateway discrepancy";
    public DateTime? ReconciliationDueUtc { get; set; }
    public bool IsDue(DateTime now) => DueUtc() <= now || ReconciliationDueUtc <= now;
    public long PartialRefundPaisa { get; set; }
    public long NetPaisa => AmountPaisa - PartialRefundPaisa;
    public const string SharingDecision = "Demo profile sharing updated";
    public const string DisputeOpened = "Confirmed transfer disputed";
    public bool SharedBy(int accountId)
    {
        var reset = Events.LastOrDefault(e => e.Action == DisputeOpened)?.Id ?? 0;
        return Events.Any(e => e.Id > reset && e.ActorId == accountId && e.Action == SharingDecision);
    }
    public Guid Version { get; set; }
    public Guid RequestKey { get; set; }
    public int ConnectionId { get; set; }
    public int FounderId { get; set; }
    public int SenderId { get; set; }
    public int? ReviewerId { get; set; }
    public FundingAgreement? Contract { get; set; }
    public int? ContractId { get; set; }
    public string Agreement { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string Beneficiary { get; set; } = "";
    public DateOnly AgreedOn { get; set; }
    public long AmountPaisa { get; set; }
    public long PriorPaisa { get; set; }
    public FundingStatus Stage { get; set; }
    public bool Active { get; set; } = true;
    public string? OrderNumber { get; set; }
    public string? ProviderReference { get; set; }
    public string? MatchedReference { get; set; }
    public bool SenderLists { get; set; }
    public bool SenderDiscloses { get; set; }
    public bool FounderLists { get; set; }
    public bool FounderDiscloses { get; set; }
    public List<FundingPaymentAttempt> Attempts { get; set; } = [];
    public List<FundingEvent> Events { get; set; } = [];
}

public sealed class FundingEvent : BaseEntity
{
    public int FundingCaseId { get; set; }
    public int? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string? Note { get; set; }
    public string? Reference { get; set; }
    public long? AmountPaisa { get; set; }
    public DateOnly? ValueDate { get; set; }
    public string? Fingerprint { get; set; }
    public FundingDocument? Document { get; set; }
}

public sealed class FundingDocument : BaseEntity
{
    public int FundingEventId { get; set; }
    public byte[] ProtectedPdf { get; set; } = [];
}

public enum AttemptStatus { Pending, Failed, Validated, Review, Resolved }

public sealed class FundingPaymentAttempt : BaseEntity, IConcurrencyAware
{
    public int FundingCaseId { get; set; }
    public string OrderNumber { get; set; } = "";
    public long AmountPaisa { get; set; }
    public AttemptStatus Status { get; set; }
    public DateTime? CheckedAtUtc { get; set; }
    public string? ProviderReference { get; set; }
    public Guid Version { get; set; }
}

public sealed class FundingAgreement : BaseEntity
{
    public static readonly IReadOnlyList<string> Types = ["Equity", "Convertible note", "SAFE", "Debt", "Grant"];
    public static readonly IReadOnlyList<string> Rounds = ["Pre-seed", "Seed", "Series A", "Series B", "Series C", "Bridge", "Other"];
    public string InvestmentType { get; set; } = "";
    public string Round { get; set; } = "";
    public long TotalPaisa { get; set; }
    public DateOnly? PaymentDue { get; set; }
    public List<FundingCase> Transfers { get; set; } = [];
}
