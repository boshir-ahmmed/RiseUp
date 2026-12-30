using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Investments;

public sealed record FundingOptions(bool Enabled, decimal GatewayCap);
public sealed record FundingTerms(decimal Amount, string? Agreement, DateOnly AgreedOn, string? Purpose, Guid RequestKey, bool Declared = false,
    string? InvestmentType = null, string? Round = null, DateOnly? PaymentDue = null, decimal? AgreementTotal = null);
public sealed record FundingAction(Guid Version, string? Command, string? Note = null, string? Reference = null,
    DateOnly? ValueDate = null, decimal? Amount = null, bool List = false, bool Disclose = false, bool Sample = false, bool Declared = false,
    int? AttemptId = null);
public sealed record FundingRoom(FundingCase Case, FundingPair Pair, bool IsInvestor, bool IsFounder,
    bool Assigned, bool Hosted, decimal Cap, bool BusinessVerified, long AllocatedPaisa, int? AgreementFileId = null, bool OtherGatewayReview = false, bool OpenDispute = false, bool PastPaymentDate = false, bool OtherActive = false)
{
    public decimal Amount => Case.AmountPaisa / 100m;
    public decimal Total => Case.PriorPaisa / 100m + Amount;
    public decimal Remaining => Math.Max(0, (Case.Contract?.TotalPaisa ?? 0) - AllocatedPaisa) / 100m;
    public bool TermsAllowed => Pair.Eligible && Pair.Accessible && Pair.Company == Case.Beneficiary &&
        Pair.FounderId == Case.FounderId && Pair.SenderId == Case.SenderId;
    public bool NeedsReconciliation => Case.Attempts.Any(a => a.Status == AttemptStatus.Review);
    public bool PaymentAllowed => TermsAllowed && BusinessVerified && !NeedsReconciliation && !OtherGatewayReview &&
        !PastPaymentDate && !(OpenDispute && Case.Stage is FundingStatus.Choose or FundingStatus.BankProof or FundingStatus.GatewayFailed
            or FundingStatus.InvestorTotal or FundingStatus.FounderTotal);
    public bool CanAddInstallment => IsInvestor && Case.Stage == FundingStatus.Confirmed && TermsAllowed &&
        Remaining > 0 && !PastPaymentDate && !OtherActive && !OpenDispute && !NeedsReconciliation && !OtherGatewayReview;
    public bool CanReadDebit => IsInvestor || Assigned || IsFounder && Case.MatchedReference != null &&
        Case.Stage is FundingStatus.InvestorTotal or FundingStatus.FounderTotal or FundingStatus.Confirmed or FundingStatus.Disputed
            or FundingStatus.Appealed or FundingStatus.Reversed or FundingStatus.Refunded;
    public bool GatewayAllowed => PaymentAllowed && Hosted && Amount >= 10 && Amount <= Cap;
    public SharingState Sharing
    {
        get
        {
            SharingChoice Choice(int id, bool list, bool amount) =>
                Case.SharedBy(id) ? new(true, list, list && amount) : default;
            var sender = Choice(Case.SenderId, Case.SenderLists, Case.SenderDiscloses);
            var founder = Choice(Case.FounderId, Case.FounderLists, Case.FounderDiscloses);
            var listed = TermsAllowed && sender.List && founder.List && Case.Stage == FundingStatus.Confirmed;
            return IsInvestor ? new(sender, founder, listed) : new(founder, sender, listed);
        }
    }
    public bool Finance => !IsInvestor && !IsFounder;
    public FundingEvent? Debit => Case.Events.LastOrDefault(e => e.Action == "Transfer receipt submitted");
    public FundingEvent? Credit => Case.Events.LastOrDefault(e => e.Action == "Deposit evidence submitted");
}
public interface IFundingFacade
{
    bool Enabled { get; }
    decimal Cap { get; }
    bool Hosted { get; }
    Task ProcessDeadlinesAsync(CancellationToken ct);
    Task<Result<FundingDashboard>> DashboardAsync(Actor actor, CancellationToken ct);
    Task<Result<List<FundingEntry>>> ListAsync(Actor actor, CancellationToken ct);
    Task<Result<FundingRoom>> GetAsync(Actor actor, int id, CancellationToken ct);
    Task<Result<int>> InstallmentAsync(Actor actor, int id, decimal amount, Guid key, bool declared, CancellationToken ct);
    Task<Result<int>> StartAsync(Actor actor, int startup, int investor, FundingTerms terms, CancellationToken ct, byte[]? agreementPdf = null);
    Task<Result> ActAsync(Actor actor, int id, FundingAction action, byte[]? pdf, CancellationToken ct);
    Task<Result<byte[]>> OpenAsync(Actor actor, int id, int eventId, CancellationToken ct);
    Task<Result<string>> CheckoutAsync(Actor actor, int id, Guid version, Uri? origin, CancellationToken ct);
    Task<Result> ReconcileAsync(string order, CancellationToken ct);
}
public interface IFundingProtector
{
    byte[] Protect(byte[] pdf);
    byte[] Unprotect(byte[] pdf);
}
