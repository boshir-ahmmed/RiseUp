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

public interface IDocumentRepository : IRepository<PrivateDocument>
{
    Task<bool> SetScanResultAsync(int id, ScanStatus result, DateTime checkedAt, CancellationToken ct);
    Task<OutboxEvent> QueueRemovalAsync(string key, CancellationToken ct);
    Task<IReadOnlyList<OutboxEvent>> PendingRemovalsAsync(CancellationToken ct);
    Task<PrivateDocument?> ReadCurrentAsync(int id, CancellationToken ct);
    Task<Startup?> GetLibraryForUpdateAsync(int startupId, CancellationToken ct);
    Task<IReadOnlyList<PrivateDocument>> ListForStartupAsync(int startupId, CancellationToken ct = default);
    Task<IReadOnlyList<PrivateDocument>> ListPendingScanAsync(int take, CancellationToken ct = default);
    Task<DocumentAccessGrant?> GetActiveGrantAsync(int documentId, int investorId, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentAccessGrant>> ListActiveGrantsForStartupAsync(int startupId, CancellationToken ct);
    Task<bool> CanShareAsync(int documentId, int investorId, CancellationToken ct);
    Task<bool> IsSharedAsync(int documentId, int investorId, CancellationToken ct);
    Task<IReadOnlyList<PrivateDocument>> ListSharedAsync(int investorId, CancellationToken ct);
    Task<bool> HasNdaAsync(int startupId, int investorId, string version, CancellationToken ct);
    Task AddNdaAsync(NdaAcceptance acceptance, CancellationToken ct);
    Task AddGrantAsync(DocumentAccessGrant grant, CancellationToken ct = default);
}
