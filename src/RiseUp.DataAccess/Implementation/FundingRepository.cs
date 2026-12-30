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
            SenderId = sender.Id, Company = s.Name, Investor = i.DisplayName, GoalBdt = s.FundingGoalBdt,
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

    public Task<decimal> FounderGoalAsync(int startupId, int founderId, CancellationToken ct) =>
        Db.Startups.Where(x => x.Id == startupId && x.OwnerAccountId == founderId && !x.IsDeleted && !x.IsSuspended)
            .Select(x => x.FundingGoalBdt).SingleOrDefaultAsync(ct);

    public Task<List<FundingPair>> ConnectionsAsync(int? startupId, int? investorId, DateTime now, CancellationToken ct) =>
        Pairs(now).Where(p => p.Accessible && (p.StartupId == startupId || p.InvestorId == investorId))
            .OrderBy(p => p.Company).ThenBy(p => p.Investor).ToListAsync(ct);

    public Task<List<ExternalFundingDecision>> DecisionsAsync(int[] connectionIds, CancellationToken ct) =>
        Db.InvestmentRevisions.Where(r => connectionIds.Contains(r.ConnectionId) &&
                !Db.InvestmentRevisions.Any(later => later.ConnectionId == r.ConnectionId && later.Id > r.Id))
            .Select(r => new ExternalFundingDecision(r.ConnectionId, r.Decision, r.ProposedByAccountId)).ToListAsync(ct);

    public Task<List<FundingLog>> HistoryAsync(int[] allowedIds, CancellationToken ct) =>
        Db.FundingEvents.Where(e => allowedIds.Contains(e.FundingCaseId)).OrderBy(e => e.Id)
            .Select(e => new FundingLog(e.Id, e.FundingCaseId, e.CreatedAtUtc, e.Action, e.AmountPaisa, e.ActorId, e.Fingerprint != null))
            .ToListAsync(ct);

    public Task<List<FundingLog>> ReviewedAsync(int actorId, CancellationToken ct) =>
        Db.FundingEvents.Where(e => e.ActorId == actorId && (e.Action == "Finance matched the evidence" ||
            e.Action == FundingCase.GatewayReviewed || e.Action == FundingCase.Upheld || e.Action == FundingCase.PartialRefund ||
            e.Action == "Simulated full refund recorded" || e.Action == "Simulated reversal recorded" ||
            e.Action == "Finance closed the case without confirmation"))
            .OrderByDescending(e => e.Id).Take(30)
            .Select(e => new FundingLog(e.Id, e.FundingCaseId, e.CreatedAtUtc, e.Action, null, null, false))
            .ToListAsync(ct);

    public Task<List<FundingEntry>> ListAsync(int? founder, int? sender, int? reviewer, DateTime now, CancellationToken ct) =>
        (from f in Set.AsNoTracking().Include(f => f.Contract).Include(f => f.Attempts)
         join p in Pairs(now) on f.ConnectionId equals p.Id
         where (founder == null || f.FounderId == founder) && (sender == null || f.SenderId == sender)
             && (reviewer == null || (f.ReviewerId == null || f.ReviewerId == reviewer) &&
                 (f.ReviewerId == reviewer || f.Stage == FundingStatus.Review || f.Stage == FundingStatus.Hold ||
                  f.Stage == FundingStatus.Disputed || f.Stage == FundingStatus.Appealed ||
                  f.Attempts.Any(a => a.Status == AttemptStatus.Review)))
         orderby f.Active descending, f.UpdatedAtUtc ?? f.CreatedAtUtc descending, f.Id descending
         select new FundingEntry(f, p)).ToListAsync(ct);

    public async Task<List<PublishedInvestment>> SharedAsync(int? startup, int? investor, DateTime now, CancellationToken ct)
    {
        // Old preview-only preferences did not authorize publication. Require new decisions from both accounts.
        var shared = await (from f in Set.AsNoTracking()
                            join p in Pairs(now) on f.ConnectionId equals p.Id
                            where (startup == null || p.StartupId == startup) && (investor == null || p.InvestorId == investor)
                                && f.Stage == FundingStatus.Confirmed && p.Accessible && p.Eligible
                                && f.FounderId == p.FounderId && f.SenderId == p.SenderId && f.Beneficiary == p.Company
                                && f.FounderLists && f.SenderLists
                                && f.Events.Any(e => e.ActorId == f.SenderId && e.Action == FundingCase.SharingDecision)
                                && f.Events.Any(e => e.ActorId == f.FounderId && e.Action == FundingCase.SharingDecision)
                            select new
                            {
                                p.StartupId, p.InvestorId, p.Company, p.Investor,
                                Amount = f.FounderDiscloses && f.SenderDiscloses ? (long?)(f.AmountPaisa - f.PartialRefundPaisa) : null,
                                Date = f.Events.Where(e => e.Action == "Deposit evidence submitted")
                                    .OrderByDescending(e => e.Id).Select(e => e.ValueDate).FirstOrDefault()
                            }).ToListAsync(ct);
        return shared.Where(x => x.Date.HasValue)
            .GroupBy(x => new { x.StartupId, x.InvestorId, x.Company, x.Investor })
            .Select(g => new PublishedInvestment(g.Key.StartupId, g.Key.Company, g.Key.InvestorId, g.Key.Investor,
                g.All(x => x.Amount.HasValue) ? g.Sum(x => x.Amount) / 100m : null,
                g.Max(x => x.Date!.Value), false, g.Count(),
                g.OrderByDescending(x => x.Date).Select(x => new SharedTransfer(x.Date!.Value, x.Amount / 100m)).ToList()))
            .OrderByDescending(x => x.AsOf).ToList();
    }

    public Task<List<int>> DueAsync(DateTime now, CancellationToken ct)
    {
        var day = now.AddDays(-1);
        var three = now.AddDays(-3);
        var week = now.AddDays(-7);
        return Set.Where(f => f.ReconciliationDueUtc <= now || (f.Stage == FundingStatus.GatewayPending ? (f.UpdatedAtUtc ?? f.CreatedAtUtc) <= day :
                f.Stage == FundingStatus.Deposit || f.Stage == FundingStatus.Review ? (f.UpdatedAtUtc ?? f.CreatedAtUtc) <= three :
                f.Stage == FundingStatus.Hold || f.Stage == FundingStatus.Disputed || f.Stage == FundingStatus.Appealed ?
                    f.ReviewerId != null && (f.UpdatedAtUtc ?? f.CreatedAtUtc) <= three :
                f.Active && (f.UpdatedAtUtc ?? f.CreatedAtUtc) <= week))
            .OrderBy(f => f.Id).Select(f => f.Id).Take(50).ToListAsync(ct);
    }

    public Task<bool> HasGatewayReviewAsync(int connectionId, int exceptCaseId, CancellationToken ct) =>
        Set.AnyAsync(f => f.ConnectionId == connectionId && f.Id != exceptCaseId &&
            f.Attempts.Any(a => a.Status == AttemptStatus.Review), ct);

    public Task<bool> ActiveAsync(int connectionId, CancellationToken ct) =>
        Set.AnyAsync(f => f.ConnectionId == connectionId && f.Active, ct);

    public Task<bool> UnresolvedAsync(int connectionId, CancellationToken ct) =>
        Set.AnyAsync(f => f.ConnectionId == connectionId &&
            (f.Stage == FundingStatus.Disputed || f.Stage == FundingStatus.Appealed), ct);

    public Task<FundingCase?> LoadAsync(int id, CancellationToken ct) =>
        Set.Include(f => f.Contract).Include(f => f.Events).Include(f => f.Attempts).AsSplitQuery().SingleOrDefaultAsync(f => f.Id == id, ct);

    public Task<FundingCase?> ByOrderAsync(string order, CancellationToken ct) =>
        Set.Include(f => f.Attempts).SingleOrDefaultAsync(f => f.Attempts.Any(a => a.OrderNumber == order), ct);

    public Task<int?> AgreementFileAsync(FundingCase transfer, CancellationToken ct) =>
        (from parent in Set
         where transfer.ContractId != null && parent.ContractId == transfer.ContractId &&
             parent.ConnectionId == transfer.ConnectionId && parent.FounderId == transfer.FounderId &&
             parent.SenderId == transfer.SenderId
         from e in parent.Events
         where e.Action == "Terms proposed" && e.Fingerprint != null && e.ActorId == transfer.SenderId
         orderby e.Id
         select (int?)e.Id).FirstOrDefaultAsync(ct);

    // Refunds and reversals remain allocated to their original contract. A replacement needs fresh terms.
    public Task<long> AllocatedAsync(int contractId, CancellationToken ct) =>
        Set.Where(f => f.ContractId == contractId && f.Stage != FundingStatus.Closed && f.Stage != FundingStatus.TestValidated)
            .SumAsync(f => f.AmountPaisa, ct);

    public Task<long> PreviousAsync(int connectionId, CancellationToken ct) =>
        Set.Where(f => f.ConnectionId == connectionId && f.Stage == FundingStatus.Confirmed)
            .SumAsync(f => f.AmountPaisa - f.PartialRefundPaisa, ct);

    public Task<bool> DuplicateAsync(int caseId, string reference, string? fingerprint, CancellationToken ct) =>
        (from e in Db.FundingEvents
         join f in Set on e.FundingCaseId equals f.Id
         where e.Action != "Terms proposed" && e.Action != FundingCase.GatewayReviewed && f.Id != caseId && f.Stage != FundingStatus.Closed &&
             (e.Reference == reference || fingerprint != null && e.Fingerprint == fingerprint) &&
             !Db.FundingEvents.Any(newer => newer.FundingCaseId == f.Id && newer.Action == e.Action && newer.Id > e.Id)
         select e.Id).AnyAsync(ct);

    public Task<bool> OpenedAsync(int reviewerId, string target, CancellationToken ct) =>
        Db.AdminAudit.AnyAsync(a => a.ActorAccountId == reviewerId && a.Target == target &&
            a.IsRestrictedContentAccess && a.Action == "Opened funding PDF", ct);

    public Task<byte[]?> DocumentAsync(int eventId, CancellationToken ct) =>
        Db.FundingDocuments.Where(d => d.FundingEventId == eventId).Select(d => d.ProtectedPdf).SingleOrDefaultAsync(ct);
}
