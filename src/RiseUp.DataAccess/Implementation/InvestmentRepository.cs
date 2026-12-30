using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;

namespace RiseUp.DataAccess.Repositories;

public sealed class InvestmentRepository(RiseUpDbContext db) : Repository<InvestmentRevision>(db), IInvestmentRepository
{
    // The consent flags alone cannot distinguish an explicit private choice from no response.
    // History is used for the UI only. It never grants publication.
    public Task<List<int>> PublicationRespondentsAsync(int revisionId, CancellationToken ct) =>
        Db.AdminAudit.Where(a => a.Target == $"investment:{revisionId}" && a.Action == "Investment publication consent"
                && a.ActorAccountId.HasValue)
            .Select(a => a.ActorAccountId!.Value).Distinct().ToListAsync(ct);

    public Task<InvestmentRevision?> LatestAsync(int connectionId, bool confirmedOnly, CancellationToken ct) =>
        Set.AsNoTracking().Where(r => r.ConnectionId == connectionId && (!confirmedOnly || r.Decision == InvestmentDecision.Confirmed))
            .OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<PublishedInvestment>> ListPublishedAsync(int? startupId, int? investorId, DateTime now, CancellationToken ct)
    {
        var confirmed = Set.AsNoTracking().Where(r => r.Decision == InvestmentDecision.Confirmed);
        var rows = await (from c in Db.Connections
                          join s in Db.Startups on c.StartupId equals s.Id
                          join i in Db.InvestorProfiles on c.InvestorId equals i.Id
                          join r in confirmed on c.Id equals r.ConnectionId
                          where (!startupId.HasValue || s.Id == startupId) && (!investorId.HasValue || i.Id == investorId)
                             && !s.IsDeleted && !s.IsSuspended && s.PublicationStatus == PublicationStatus.Published
                             && r.CompanyApprovedPublication && r.InvestorApprovedPublication
                             && !i.IsDeleted && !i.IsSuspended && i.VerificationStatus == VerificationStatus.Verified && i.VerifiedUntilUtc > now
                             && !confirmed.Any(newer => newer.ConnectionId == c.Id && newer.Id > r.Id)
                          orderby r.AsOf descending, r.Id descending
                          select new { c.StartupId, s.Name, c.InvestorId, i.DisplayName, AmountPaisa = r.CompanyApprovedAmount && r.InvestorApprovedAmount ? (long?)r.AmountPaisa : null, r.AsOf, Reviewed = r.EvidenceKey != null })
                          .ToListAsync(ct);
        return rows.Select(r => new PublishedInvestment(r.StartupId, r.Name, r.InvestorId, r.DisplayName, r.AmountPaisa / 100m, r.AsOf, r.Reviewed)).ToList();
    }
}
