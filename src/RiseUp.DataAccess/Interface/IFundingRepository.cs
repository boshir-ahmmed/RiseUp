using RiseUp.Entities.Connections;

namespace RiseUp.Entities.Abstractions;

public sealed record FundingPair
{
    public required int Id { get; init; }
    public required int StartupId { get; init; }
    public required int InvestorId { get; init; }
    public required int FounderId { get; init; }
    public required int SenderId { get; init; }
    public required string Company { get; init; }
    public required string Investor { get; init; }
    public decimal GoalBdt { get; init; }
    public required bool Eligible { get; init; }
    public required bool Accessible { get; init; }
}
public sealed record ExternalFundingDecision(int ConnectionId, InvestmentDecision Decision, int ProposedBy);
public sealed record FundingEntry(FundingCase Case, FundingPair Pair);

// The activity feed deliberately excludes notes, bank references, fingerprints and document content.
public sealed record FundingLog(int EventId, int CaseId, DateTime AtUtc, string Action, long? Paisa, int? ActorId, bool HasFile);

public interface IFundingRepository : IRepository<FundingCase>
{
    Task<FundingPair?> PairAsync(int startupId, int investorId, DateTime now, CancellationToken ct);
    Task<FundingPair?> PairAsync(int connectionId, DateTime now, CancellationToken ct);
    Task<decimal> FounderGoalAsync(int startupId, int founderId, CancellationToken ct);
    Task<List<FundingPair>> ConnectionsAsync(int? startupId, int? investorId, DateTime now, CancellationToken ct);
    Task<List<ExternalFundingDecision>> DecisionsAsync(int[] connectionIds, CancellationToken ct);
    Task<List<FundingLog>> HistoryAsync(int[] allowedIds, CancellationToken ct);
    Task<List<FundingLog>> ReviewedAsync(int actorId, CancellationToken ct);
    Task<List<FundingEntry>> ListAsync(int? founder, int? sender, int? reviewer, DateTime now, CancellationToken ct);
    Task<List<PublishedInvestment>> SharedAsync(int? startup, int? investor, DateTime now, CancellationToken ct);
    Task<List<int>> DueAsync(DateTime now, CancellationToken ct);
    Task<bool> HasGatewayReviewAsync(int connectionId, int exceptCaseId, CancellationToken ct);
    Task<bool> ActiveAsync(int connectionId, CancellationToken ct);
    Task<bool> UnresolvedAsync(int connectionId, CancellationToken ct);
    Task<FundingCase?> LoadAsync(int id, CancellationToken ct);
    Task<FundingCase?> ByOrderAsync(string order, CancellationToken ct);
    Task<int?> AgreementFileAsync(FundingCase transfer, CancellationToken ct);
    Task<long> AllocatedAsync(int contractId, CancellationToken ct);
    Task<long> PreviousAsync(int connectionId, CancellationToken ct);
    Task<bool> DuplicateAsync(int caseId, string reference, string? fingerprint, CancellationToken ct);
    Task<bool> OpenedAsync(int reviewerId, string target, CancellationToken ct);
    Task<byte[]?> DocumentAsync(int eventId, CancellationToken ct);
}
