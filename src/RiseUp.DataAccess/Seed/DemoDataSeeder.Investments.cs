using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Investors;
using RiseUp.Framework.Time;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private async Task AddInvestmentAsync(DemoCompany company, InvestorProfile partner, int slot,
        StartupInvestorConnection link, DateTime now, CancellationToken ct)
    {
        var (n, startup, founder) = company;
        var decision = slot == 2 ? (n % 5) switch
        {
            0 or 1 => InvestmentDecision.Pending,
            2 => InvestmentDecision.Declined,
            3 => InvestmentDecision.Withdrawn,
            _ => InvestmentDecision.Confirmed
        } : InvestmentDecision.Confirmed;
        var fromInvestor = (n + slot) % 2 == 0;
        var proposer = fromInvestor ? partner.AccountId : founder.Id;
        var recipient = fromInvestor ? founder.Id : partner.AccountId;
        var confirmed = decision == InvestmentDecision.Confirmed;
        var published = confirmed && !(slot == 2 && n % 10 == 9);
        var amountVisible = published && !(slot == 1 && n % 3 != 1);
        var amount = Math.Min(partner.TicketMaxBdt, partner.TicketMinBdt + 125_000m * (1 + (n * 7 + slot) % 16));
        var submitted = now.AddDays(decision == InvestmentDecision.Pending ? -1 : -4 - (n + slot) % 8);
        var revision = new InvestmentRevision
        {
            ConnectionId = link.Id, AmountPaisa = (long)(amount * 100), AsOf = DhakaTime.ToDhakaDate(submitted),
            CreatedAtUtc = submitted, ProposedByAccountId = proposer, Decision = decision,
            DecidedByAccountId = decision switch { InvestmentDecision.Pending => null, InvestmentDecision.Withdrawn => proposer, _ => recipient },
            CompanyApprovedPublication = confirmed, InvestorApprovedPublication = published,
            CompanyApprovedAmount = amountVisible, InvestorApprovedAmount = amountVisible
        };
        if (decision == InvestmentDecision.Pending || confirmed && (n + slot) % 2 == 0)
        {
            var pdf = MinimalPdf("Sample investment statement", [startup.Name, partner.DisplayName,
                $"Cumulative amount: BDT {amount:N2}", $"As of {revision.AsOf:yyyy-MM-dd}", "Fictional example. No funds were transferred."]);
            revision.EvidenceKey = await SavePrivateAsync(new MemoryStream(pdf), "Demo-investment.pdf", ct);
            if (confirmed) revision.EvidenceOpenedByAccountId = recipient;
        }
        db.InvestmentRevisions.Add(revision);
        if (decision == InvestmentDecision.Pending)
            db.Notifications.Add(new() { RecipientAccountId = recipient,
                Text = $"{(fromInvestor ? partner.DisplayName : startup.Name)} asked you to confirm an investment amount.",
                Link = $"/investments/{startup.Id}/{partner.Id}", CreatedAtUtc = submitted });
    }
}
