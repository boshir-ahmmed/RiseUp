using RiseUp.Entities.Connections;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed record FundingSummary(decimal Net, decimal Committed, decimal Pending, decimal Returned,
    decimal DisputedAmount, int Partners, int Confirmations, decimal Target)
{
    public decimal Proposed { get; init; }
    public decimal OnHold { get; init; }
    public decimal ProjectedRemaining => Math.Max(0, Remaining - Committed - Pending);
    public decimal Remaining => Math.Max(0, Target - Net);
    public decimal Percent => Target <= 0 ? 0 : Math.Min(100, decimal.Truncate(1000 * Net / Target) / 10);

    public static decimal? DisclosedTotal(IEnumerable<PublishedInvestment> investments)
    {
        var amounts = investments.Where(i => i.SimulatedTransfers > 0)
            .SelectMany(i => i.History ?? []).Where(t => t.AmountBdt.HasValue).ToList();
        return amounts.Count == 0 ? null : amounts.Sum(t => t.AmountBdt);
    }

    public static FundingSummary From(IEnumerable<FundingCase> cases, decimal target = 0)
    {
        var rows = cases.ToList();
        decimal Sum(params FundingStatus[] stages) => rows.Where(x => stages.Contains(x.Stage)).Sum(x => x.NetPaisa / 100m);
        var confirmed = rows.Where(x => x.Stage == Confirmed).ToList();
        return new(Sum(Confirmed), Sum(Choose, BankProof, GatewayFailed),
            Sum(Deposit, CorrectFounder, CorrectInvestor, Review, InvestorTotal, FounderTotal),
            Sum(Refunded, Reversed) + rows.Sum(x => x.PartialRefundPaisa / 100m),
            Sum(Disputed, Appealed), confirmed.Select(x => x.ConnectionId).Distinct().Count(),
            confirmed.Count, target)
        {
            Proposed = Sum(Terms),
            OnHold = rows.Where(x => x.Stage == Hold && x.OrderNumber == null).Sum(x => x.NetPaisa / 100m)
        };
    }
}
