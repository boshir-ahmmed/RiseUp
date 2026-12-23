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
    public async Task<IReadOnlyList<PrivateDocument>> ListForStartupAsync(int startupId, CancellationToken ct = default) =>
        await Set.Where(d => d.StartupId == startupId).OrderBy(d => d.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<PrivateDocument>> ListPendingScanAsync(int take, CancellationToken ct = default) =>
        await Set.Where(d => d.ScanStatus == ScanStatus.Pending &&
            (d.UpdatedAtUtc == null || d.UpdatedAtUtc <= clock.UtcNow.AddMinutes(-5)))
            .OrderBy(d => d.UpdatedAtUtc ?? d.CreatedAtUtc).ThenBy(d => d.Id).Take(take).ToListAsync(ct);
    public Task<DocumentAccessGrant?> GetActiveGrantAsync(int documentId, int investorId, CancellationToken ct = default) =>
        Db.DocumentAccessGrants.FirstOrDefaultAsync(g => g.DocumentId == documentId && g.InvestorId == investorId && g.RevokedAtUtc == null, ct);
    public async Task<IReadOnlyList<DocumentAccessGrant>> ListActiveGrantsForStartupAsync(int startupId, CancellationToken ct) =>
        await Db.DocumentAccessGrants.AsNoTracking().Where(g => g.RevokedAtUtc == null &&
            Set.Any(d => d.Id == g.DocumentId && d.StartupId == startupId)).ToListAsync(ct);
    public async Task<IReadOnlyList<PrivateDocument>> ListSharedAsync(int investorId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(d => d.ScanStatus == ScanStatus.Clean &&
            Db.Startups.Any(s => s.Id == d.StartupId && !s.IsDeleted && !s.IsSuspended) &&
            Db.DocumentAccessGrants.Any(g => g.DocumentId == d.Id && g.InvestorId == investorId && g.RevokedAtUtc == null))
            .OrderByDescending(d => d.Id).ToListAsync(ct);
    public Task<bool> HasNdaAsync(int startupId, int investorId, string version, CancellationToken ct) =>
        Db.Set<NdaAcceptance>().AnyAsync(a => a.StartupId == startupId && a.InvestorId == investorId && a.AgreementVersion == version, ct);
    public async Task AddNdaAsync(NdaAcceptance acceptance, CancellationToken ct) => await Db.Set<NdaAcceptance>().AddAsync(acceptance, ct);
    public async Task AddGrantAsync(DocumentAccessGrant grant, CancellationToken ct = default) => await Db.DocumentAccessGrants.AddAsync(grant, ct);
}
