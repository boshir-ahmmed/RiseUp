using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Wallets;

namespace RiseUp.Entities.Abstractions;

public sealed record PitchPairState(int InvestorId, bool Blocked, bool Connected, bool Pending, bool CoolingDown);

public interface IConnectionRepository : IRepository<ConnectionRequest>
{
    Task<IReadOnlyList<PitchPairState>> PitchPairStatesAsync(int startupId, int[] investorIds, DateTime now, CancellationToken ct);
    Task<PitchActivity> GetPitchActivityAsync(int investorId, DateTime since, DateTime now, CancellationToken ct);
    Task<ConnectionRequest?> GetLatestForPairAsync(int startupId, int investorId, CancellationToken ct);
    Task ExpirePairAsync(int startupId, int investorId, DateTime now, CancellationToken ct);
    Task<ConnectionRequest?> GetPendingForPairAsync(int startupId, int investorId, CancellationToken ct = default);
    Task<ConnectionRequest?> GetActiveCooldownAsync(int startupId, int investorId, RequestType type, DateTime nowUtc, CancellationToken ct = default);
    Task<IReadOnlyList<ConnectionRequest>> ListForStartupAsync(int startupId, CancellationToken ct = default);
    Task<IReadOnlyList<ConnectionRequest>> ListForInvestorAsync(int investorId, CancellationToken ct = default);
    Task<IReadOnlyList<ConnectionRequest>> ListPendingDueAsync(DateTime nowUtc, int take, CancellationToken ct = default);
    Task<IReadOnlyList<ConnectionRequest>> ListPendingForStartupAsync(int startupId, CancellationToken ct = default);
    Task<IReadOnlyList<ConnectionRequest>> ListPendingForInvestorAsync(int investorId, CancellationToken ct = default);
    Task<IReadOnlyList<StartupInvestorConnection>> ListStartupConnectionsAsync(int startupId, CancellationToken ct);
    Task<IReadOnlyList<StartupInvestorConnection>> ListInvestorConnectionsAsync(int investorId, CancellationToken ct);
    Task<StartupInvestorConnection?> GetConnectionAsync(int startupId, int investorId, CancellationToken ct = default);
    Task AddConnectionAsync(StartupInvestorConnection connection, CancellationToken ct = default);
    Task<IReadOnlyList<int>> BlockedInvestorsAsync(int startupId, CancellationToken ct);
    Task<IReadOnlyList<int>> BlockedStartupsAsync(int investorId, CancellationToken ct);
    Task<BlockRelationship?> GetBlockAsync(int startupId, int investorId, CancellationToken ct = default);
    Task AddBlockAsync(BlockRelationship block, CancellationToken ct = default);
    void RemoveBlock(BlockRelationship block);
    Task<InvitationDailyCounter?> GetCounterAsync(int investorId, DateOnly dhakaDate, CancellationToken ct = default);
    Task AddCounterAsync(InvitationDailyCounter counter, CancellationToken ct = default);
    Task<PitchDraft?> GetDraftByKeyAsync(int startupId, string key, CancellationToken ct);
    Task<PitchDraft?> ReadDraftSnapshotAsync(int draftId, CancellationToken ct);
    Task<PitchDraft?> GetDraftAsync(int draftId, CancellationToken ct = default);
    Task<IReadOnlyList<PitchDraft>> ListDraftsAsync(int startupId, CancellationToken ct = default);
    Task AddDraftAsync(PitchDraft draft, CancellationToken ct = default);
    void RemoveDraft(PitchDraft draft);
}
