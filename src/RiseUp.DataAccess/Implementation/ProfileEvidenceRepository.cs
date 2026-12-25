using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Common;
namespace RiseUp.DataAccess.Repositories;

public sealed class ProfileEvidenceRepository(RiseUpDbContext db) : Repository<ProfileEvidence>(db), IProfileEvidenceRepository
{
    private const string Removal = "evidence.delete";

    public Task<bool> HasNewerAffiliationAsync(int investorId, int id, CancellationToken ct) =>
        Set.AnyAsync(e => e.InvestorId == investorId && e.Id > id, ct);

    public async Task QueueRemovalAsync(string key, CancellationToken ct) =>
        await Db.Outbox.AddAsync(new OutboxEvent { Type = Removal, Payload = key }, ct);

    public async Task<IReadOnlyList<OutboxEvent>> PendingRemovalsAsync(CancellationToken ct) =>
        await Db.Outbox.Where(e => e.Type == Removal && e.ProcessedAtUtc == null &&
                !Set.Any(row => row.StorageKey == e.Payload || row.ApprovedStorageKey == e.Payload))
            .OrderBy(e => e.UpdatedAtUtc ?? e.CreatedAtUtc).ThenBy(e => e.Id).Take(50).ToListAsync(ct);

    public async Task<IReadOnlyList<ProfileEvidence>> ListDeletedSubjectsAsync(CancellationToken ct) =>
        await Set.Where(e => (e.DraftDetails != null || e.SubmittedDetails != null || e.ApprovedDetails != null || e.StorageKey != null || e.ApprovedStorageKey != null || e.ReferenceUrl != null || e.ApprovedReferenceUrl != null || e.ApprovedLegalName != null || e.RegistrySource != null) &&
            (Db.UserAccounts.Any(a => a.Id == e.AccountId && a.DeletedAtUtc != null) ||
             Db.Startups.Any(s => s.Id == e.StartupId && s.IsDeleted) ||
             Db.TeamAccounts.Any(t => t.Id == e.TeamAccountId && (t.Status == TeamAccountStatus.Deleted || Db.Startups.Any(s => s.Id == t.StartupId && s.IsDeleted)))))
            .Take(100).ToListAsync(ct);
    public async Task<IReadOnlyList<ProfileEvidence>> ListForTeamAsync(int teamAccountId, CancellationToken ct) =>
        await Set.Where(e => e.TeamAccountId == teamAccountId).OrderByDescending(e => e.Id).ToListAsync(ct);
    public async Task<IReadOnlyList<ProfileEvidence>> ListAsync(int? accountId, int? startupId, CancellationToken ct)
    {
        var rows = Set.Where(e => e.InvestorId == null || !Set.Any(next => next.InvestorId == e.InvestorId && next.Id > e.Id))
            .Where(e => (!accountId.HasValue || e.AccountId == accountId) && (!startupId.HasValue || e.StartupId == startupId));
        if (accountId is null && startupId is null)
        {
            // Do not keep showing private references in the review queue until the erasure job runs.
            rows = rows.Where(e =>
                !Db.UserAccounts.Any(a => a.Id == e.AccountId && a.DeletedAtUtc != null) &&
                !Db.Startups.Any(s => s.Id == e.StartupId && (s.IsDeleted || s.IsSuspended ||
                    e.Required && (e.LegalStructure != s.LegalStructure || e.AccountId != s.OwnerAccountId))) &&
                !Db.InvestorProfiles.Any(i => i.Id == e.InvestorId && (i.IsDeleted || i.IsSuspended)) &&
                !Db.TeamAccounts.Any(t => t.Id == e.TeamAccountId && (t.Status != TeamAccountStatus.Active ||
                    Db.Startups.Any(s => s.Id == t.StartupId && (s.IsDeleted || s.IsSuspended)))));
        }
        return await rows.OrderByDescending(e => e.Id).ToListAsync(ct);
    }
}
