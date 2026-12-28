using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;

namespace RiseUp.DataAccess.Repositories;

public sealed class FundingRepository(RiseUpDbContext db) : Repository<FundingCase>(db), IFundingRepository
{
    private IQueryable<FundingPair> Pairs(DateTime now)
    {
        var unavailable = InvestorRepository.UnavailableAffiliations(Db, now);
        return from c in Db.Connections
        join s in Db.Startups on c.StartupId equals s.Id
        join i in Db.InvestorProfiles on c.InvestorId equals i.Id
        join owner in Db.UserAccounts on s.OwnerAccountId equals owner.Id
        join sender in Db.UserAccounts on i.AccountId equals sender.Id
        select new FundingPair
        {
            Id = c.Id, StartupId = s.Id, InvestorId = i.Id, FounderId = owner.Id,
            SenderId = sender.Id, Company = s.Name, Investor = i.DisplayName,
            Eligible = s.PublicationStatus == PublicationStatus.Published && s.VerificationStatus == VerificationStatus.Verified &&
                s.VerifiedUntilUtc > now && i.VerificationStatus == VerificationStatus.Verified && i.VerifiedUntilUtc > now &&
                i.AffiliationVerified && !unavailable.Contains(i.Id),
            Accessible = !s.IsDeleted && !s.IsSuspended && !i.IsDeleted && !i.IsSuspended &&
                owner.DeletedAtUtc == null && !owner.IsSuspended && sender.DeletedAtUtc == null && !sender.IsSuspended &&
                !Db.Blocks.Any(b => b.StartupId == c.StartupId && b.InvestorId == c.InvestorId)
        };
    }

    public Task<FundingPair?> PairAsync(int startupId, int investorId, DateTime now, CancellationToken ct) =>
        Pairs(now).SingleOrDefaultAsync(p => p.StartupId == startupId && p.InvestorId == investorId, ct);

    public Task<FundingPair?> PairAsync(int connectionId, DateTime now, CancellationToken ct) =>
        Pairs(now).SingleOrDefaultAsync(p => p.Id == connectionId, ct);

    public Task<List<FundingEntry>> ListAsync(int? founder, int? sender, DateTime now, CancellationToken ct) =>
        (from f in Set.AsNoTracking()
         join p in Pairs(now) on f.ConnectionId equals p.Id
         where (founder == null || f.FounderId == founder) && (sender == null || f.SenderId == sender)
         orderby f.Active descending, f.UpdatedAtUtc ?? f.CreatedAtUtc descending, f.Id descending
         select new FundingEntry(f, p)).ToListAsync(ct);

    public Task<FundingCase?> LoadAsync(int id, CancellationToken ct) =>
        Set.Include(f => f.Events).SingleOrDefaultAsync(f => f.Id == id, ct);

    public Task<FundingCase?> ByOrderAsync(string order, CancellationToken ct) =>
        Set.SingleOrDefaultAsync(f => f.OrderNumber == order, ct);

    public Task<long> PreviousAsync(int connectionId, CancellationToken ct) =>
        Set.Where(f => f.ConnectionId == connectionId && f.Stage == FundingStatus.Confirmed)
            .OrderByDescending(f => f.Id).Select(f => f.PriorPaisa + f.AmountPaisa).FirstOrDefaultAsync(ct);

    public Task<bool> DuplicateAsync(int caseId, string reference, string? fingerprint, CancellationToken ct) =>
        Db.FundingEvents.AnyAsync(e => e.FundingCaseId != caseId &&
            (e.Reference == reference || fingerprint != null && e.Fingerprint == fingerprint), ct);

    public Task<bool> OpenedAsync(int reviewerId, string target, CancellationToken ct) =>
        Db.AdminAudit.AnyAsync(a => a.ActorAccountId == reviewerId && a.Target == target &&
            a.IsRestrictedContentAccess && a.Action == "Opened funding PDF", ct);

    public Task<byte[]?> DocumentAsync(int eventId, CancellationToken ct) =>
        Db.FundingDocuments.Where(d => d.FundingEventId == eventId).Select(d => d.ProtectedPdf).SingleOrDefaultAsync(ct);
}
