using RiseUp.Entities.Connections;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed record FundingSummary(decimal Net, decimal Committed, decimal Pending, decimal Returned,
    decimal DisputedAmount, int Partners, int Confirmations, decimal Target)
{
    public decimal Remaining => Math.Max(0, Target - Net);
    public decimal Percent => Target <= 0 ? 0 : Math.Min(100, decimal.Truncate(1000 * Net / Target) / 10);

    public static FundingSummary From(IEnumerable<FundingCase> cases, decimal target = 0)
    {
        var rows = cases.ToList();
        decimal Sum(params FundingStatus[] stages) => rows.Where(x => stages.Contains(x.Stage)).Sum(x => x.AmountPaisa / 100m);
        var confirmed = rows.Where(x => x.Stage == Confirmed).ToList();
        return new(Sum(Confirmed), Sum(Choose, BankProof, GatewayFailed),
            Sum(Deposit, CorrectFounder, CorrectInvestor, Review, InvestorTotal, FounderTotal, Hold, GatewayPending),
            Sum(Refunded, Reversed), Sum(Disputed, Appealed), confirmed.Select(x => x.ConnectionId).Distinct().Count(),
            confirmed.Count, target);
    }
}
