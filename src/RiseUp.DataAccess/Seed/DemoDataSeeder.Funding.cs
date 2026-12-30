using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Framework.Time;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    // Opt-in, private examples. Never add transfers to a connection a participant has already used.
    private async Task SeedFundingExamplesAsync(CancellationToken ct)
    {
        const string edition = "demo-funding-2026-01";
        if (await db.AdminAudit.AnyAsync(x => x.CorrelationId == edition, ct)) return;
        var finance = await db.UserAccounts.Where(x => x.NormalizedEmail == "FINANCE@RISEUP.EXAMPLE" &&
            x.AdminRole == AdminRole.FinanceAdmin && !x.IsSuspended && x.DeletedAtUtc == null)
            .Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        if (finance == null) return;
        var now = clock.UtcNow;
        var accounts = Enumerable.Range(0, FounderCount).Select(n => DemoEmail("founder", n))
            .Concat(Enumerable.Range(0, InvestorCount).Select(n => DemoEmail("investor", n)))
            .Concat(Portraits.Take(13).Select(p => p.Email)).Select(x => x.ToUpperInvariant()).ToArray();
        var examples = await (from c in db.Connections
            join s in db.Startups on c.StartupId equals s.Id
            join i in db.InvestorProfiles on c.InvestorId equals i.Id
            join owner in db.UserAccounts on s.OwnerAccountId equals owner.Id
            join sender in db.UserAccounts on i.AccountId equals sender.Id
            where accounts.Contains(owner.NormalizedEmail) && accounts.Contains(sender.NormalizedEmail)
                && owner.PrimaryRole == PrimaryRole.Founder && sender.PrimaryRole == PrimaryRole.Investor
                && !owner.IsSuspended && !sender.IsSuspended && owner.DeletedAtUtc == null && sender.DeletedAtUtc == null
                && !s.IsDeleted && !i.IsDeleted && !s.IsSuspended && !i.IsSuspended
                && !db.Blocks.Any(b => b.StartupId == s.Id && b.InvestorId == i.Id)
                && !db.FundingCases.Any(f => f.ConnectionId == c.Id)
                && db.ConnectionRequests.Any(r => r.StartupId == s.Id && r.InvestorId == i.Id &&
                    r.Status == RequestStatus.Accepted && (r.IdempotencyKey == "seed:r0" ||
                        r.IdempotencyKey.StartsWith("network:pitch:") || r.IdempotencyKey.StartsWith("trust:invite:")))
            orderby owner.NormalizedEmail == "FARHAN@NODIFREIGHT.EXAMPLE" descending,
                sender.NormalizedEmail == "SADIA@PADMAVC.EXAMPLE" descending, c.Id
            select new { c.Id, c.CreatedAtUtc, s.Name, s.OwnerAccountId, i.AccountId,
                Featured = owner.NormalizedEmail == "FARHAN@NODIFREIGHT.EXAMPLE" && sender.NormalizedEmail == "SADIA@PADMAVC.EXAMPLE" })
            .Take(60).ToListAsync(ct);
        if (examples.Count == 0) return;
        int n = 0;
        foreach (var link in examples)
        {
            var stage = link.Featured ? Confirmed : (n % 10) switch
            {
                1 => Terms, 2 => Choose, 3 => Deposit, 4 => Review, 5 => Refunded, 6 => Disputed, _ => Confirmed
            };
            var amount = (link.Featured ? 300000L : 50000L + n * 12500L) * 100;
            var reference = $"DEMO-RF-{link.Id}";
            var active = stage is Terms or Choose or Deposit or Review;
            var when = active || stage == Disputed ? now.AddHours(-1) : now.AddDays(-1 - n % 31);
            if (when < link.CreatedAtUtc) when = link.CreatedAtUtc;
            var date = DhakaTime.ToDhakaDate(when);
            var f = new FundingCase
            {
                ConnectionId = link.Id, FounderId = link.OwnerAccountId, SenderId = link.AccountId,
                RequestKey = Guid.NewGuid(), Beneficiary = link.Name, AgreedOn = date,
                CreatedAtUtc = when, Agreement = $"PRACTICE-{link.Id}", Purpose = "Fictional expansion example",
                Stage = stage, Active = active, AmountPaisa = amount,
                Contract = new FundingAgreement { TotalPaisa = link.Featured ? 2 * amount : amount,
                    InvestmentType = n % 3 == 0 ? "Equity" : "Grant", Round = n % 2 == 0 ? "Seed" : "Pre-seed", CreatedAtUtc = when }
            };
            void Add(string action, int? who, bool proof = false, long? refund = null) =>
                f.Events.Add(new FundingEvent { ActorId = who, Action = action, CreatedAtUtc = when,
                    Reference = proof ? reference : null, ValueDate = proof ? date : null, AmountPaisa = proof ? amount : refund });
            Add("Terms proposed", f.SenderId);
            if (stage != Terms) Add("Founder confirmed terms", f.FounderId);
            if (stage is not (Terms or Choose))
            {
                Add("Bank transfer selected", f.SenderId);
                Add("Transfer receipt submitted", f.SenderId, true);
                if (stage != Deposit) Add("Deposit evidence submitted", f.FounderId, true);
            }
            if (!active)
            {
                f.MatchedReference = reference;
                Add("Finance reviewer assigned", finance);
                Add("Finance matched the evidence", finance);
                Add("Investor confirmed the total", f.SenderId);
                Add(FundingCase.ConfirmedAction, f.FounderId);
                var partial = stage == Confirmed && n % 10 == 7;
                if (stage is Disputed or Refunded || partial) Add(FundingCase.DisputeOpened, f.FounderId);
                if (stage == Refunded || partial)
                {
                    Add("Finance reviewer assigned", finance);
                    if (partial)
                    {
                        f.PartialRefundPaisa = amount / 4;
                        Add(FundingCase.PartialRefund, finance, refund: f.PartialRefundPaisa);
                    }
                    else Add("Simulated full refund recorded", finance);
                }
            }
            db.FundingCases.Add(f);
            n++;
        }
        db.AdminAudit.Add(new() { ActorRole = "Development seeder", Action = "Installed fictional funding examples",
            Target = edition, Reason = "Private funding rehearsal. No wallet entries or public consent.", CorrelationId = edition });
        await db.SaveChangesAsync(ct);
    }
}
