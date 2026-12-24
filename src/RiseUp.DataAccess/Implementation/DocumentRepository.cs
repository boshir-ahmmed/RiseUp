using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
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

namespace RiseUp.DataAccess.Repositories;

public sealed class DocumentRepository(RiseUpDbContext db, RiseUp.Framework.Time.IClock clock) : Repository<PrivateDocument>(db), IDocumentRepository
{
    private const string Removal = "library.delete";

    public async Task<OutboxEvent> QueueRemovalAsync(string key, CancellationToken ct)
    {
        var entry = new OutboxEvent { Type = Removal, Payload = key };
        await Db.Outbox.AddAsync(entry, ct);
        return entry;
    }

    public async Task<IReadOnlyList<OutboxEvent>> PendingRemovalsAsync(CancellationToken ct) =>
        await Db.Outbox.Where(e => e.Type == Removal && e.ProcessedAtUtc == null)
            .OrderBy(e => e.UpdatedAtUtc ?? e.CreatedAtUtc).ThenBy(e => e.Id).Take(50).ToListAsync(ct);

    // A file may have been removed or processed by another worker during its scan.
    public async Task<bool> SetScanResultAsync(int id, ScanStatus result, DateTime checkedAt, CancellationToken ct) =>
        await Set.Where(d => d.Id == id && d.ScanStatus == ScanStatus.Pending)
            .ExecuteUpdateAsync(change => change.SetProperty(d => d.ScanStatus, result)
                .SetProperty(d => d.UpdatedAtUtc, checkedAt), ct) == 1;

    public Task<PrivateDocument?> ReadCurrentAsync(int id, CancellationToken ct) =>
        Set.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct);

    // Serialize quota and grant decisions for this library inside the caller's transaction.
    // SQLite already serializes writers. SQL Server needs an update lock before counting rows.
    public Task<Startup?> GetLibraryForUpdateAsync(int startupId, CancellationToken ct)
    {
        var startup = Db.Database.IsSqlServer()
            ? Db.Startups.FromSql($"SELECT * FROM [Startups] WITH (UPDLOCK) WHERE [Id] = {startupId}")
            : Db.Startups.Where(s => s.Id == startupId);
        return startup.AsNoTracking().SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<PrivateDocument>> ListForStartupAsync(int startupId, CancellationToken ct = default) =>
        await Set.AsNoTracking().Where(d => d.StartupId == startupId).OrderBy(d => d.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<PrivateDocument>> ListPendingScanAsync(int take, CancellationToken ct = default) =>
        await Set.AsNoTracking().Where(d => d.ScanStatus == ScanStatus.Pending &&
            (d.UpdatedAtUtc == null || d.UpdatedAtUtc <= clock.UtcNow.AddMinutes(-5)))
            .OrderBy(d => d.UpdatedAtUtc ?? d.CreatedAtUtc).ThenBy(d => d.Id).Take(take).ToListAsync(ct);
    public Task<DocumentAccessGrant?> GetActiveGrantAsync(int documentId, int investorId, CancellationToken ct = default) =>
        Db.DocumentAccessGrants.FirstOrDefaultAsync(g => g.DocumentId == documentId && g.InvestorId == investorId && g.RevokedAtUtc == null, ct);
    public async Task<IReadOnlyList<DocumentAccessGrant>> ListActiveGrantsForStartupAsync(int startupId, CancellationToken ct) =>
        await Db.DocumentAccessGrants.AsNoTracking().Where(g => g.RevokedAtUtc == null &&
            Set.Any(d => d.Id == g.DocumentId && d.StartupId == startupId)).ToListAsync(ct);
    private IQueryable<PrivateDocument> ShareableWith(int investorId) =>
        Set.AsNoTracking().Where(d => d.ScanStatus == ScanStatus.Clean &&
            Db.Connections.Any(c => c.StartupId == d.StartupId && c.InvestorId == investorId) &&
            !Db.Blocks.Any(b => b.StartupId == d.StartupId && b.InvestorId == investorId) &&
            Db.Startups.Any(s => s.Id == d.StartupId && !s.IsDeleted && !s.IsSuspended));

    public Task<bool> CanShareAsync(int documentId, int investorId, CancellationToken ct) =>
        ShareableWith(investorId).AnyAsync(d => d.Id == documentId, ct);

    private IQueryable<PrivateDocument> SharedWith(int investorId) =>
        ShareableWith(investorId).Where(d => Db.DocumentAccessGrants.Any(g => g.DocumentId == d.Id && g.InvestorId == investorId && g.RevokedAtUtc == null));

    public Task<bool> IsSharedAsync(int documentId, int investorId, CancellationToken ct) =>
        SharedWith(investorId).AnyAsync(d => d.Id == documentId, ct);

    public async Task<IReadOnlyList<PrivateDocument>> ListSharedAsync(int investorId, CancellationToken ct) =>
        await SharedWith(investorId).OrderByDescending(d => d.Id).ToListAsync(ct);
    public Task<bool> HasNdaAsync(int startupId, int investorId, string version, CancellationToken ct) =>
        Db.Set<NdaAcceptance>().AnyAsync(a => a.StartupId == startupId && a.InvestorId == investorId && a.AgreementVersion == version, ct);
    public async Task AddNdaAsync(NdaAcceptance acceptance, CancellationToken ct) => await Db.Set<NdaAcceptance>().AddAsync(acceptance, ct);
    public async Task AddGrantAsync(DocumentAccessGrant grant, CancellationToken ct = default) => await Db.DocumentAccessGrants.AddAsync(grant, ct);
}
