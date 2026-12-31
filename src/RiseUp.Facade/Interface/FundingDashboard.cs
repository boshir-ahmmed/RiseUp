using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Connections;
using RiseUp.Framework.Time;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Facade.Investments;

public sealed record FundingRow(FundingEntry Entry, string Next, bool MyTurn, DateTime? Due, bool Issue)
{
    public string? Visibility { get; init; }
    public bool Overdue { get; init; }
    public FundingCase Case => Entry.Case;
    public bool Finished => !Case.Active && !Issue;
    public bool HasReceipt => Case.Stage is Confirmed or TestValidated or Refunded or Reversed;
    public static int Step(FundingStatus stage) => stage switch
    {
        Terms => 2,
        Choose or GatewayPending or GatewayFailed or BankProof or CorrectInvestor or TestValidated => 3,
        Deposit or CorrectFounder => 4,
        Closed => 0,
        _ => 5
    };

    public bool Matches(string? tab, string? query, string? round, string? type)
    {
        if (!string.IsNullOrWhiteSpace(query) &&
            !$"RF-{Case.Id} {Entry.Pair.Company} {Entry.Pair.Investor} {Case.Agreement}".Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrEmpty(round) && Case.Contract?.Round != round ||
            !string.IsNullOrEmpty(type) && Case.Contract?.InvestmentType != type) return false;
        return tab switch
        {
            "action" => MyTurn,
            "waiting" => !MyTurn && !Finished,
            "hold" => Issue,
            "gateway" => Case.Attempts.Count > 0,
            "complete" => Finished,
            "confirmed" => Case.Stage == Confirmed,
            "returned" => Case.PartialRefundPaisa > 0 || Case.Stage is Refunded or Reversed,
            "mine" => Case.ReviewerId.HasValue,
            "claim" => MyTurn && Case.ReviewerId == null,
            "late" => Overdue,
            _ => true
        };
    }
}

public sealed record FundingChange(DateOnly Day, decimal Amount);
public sealed record FundingPeriod(DateOnly Start, decimal Movement, decimal Closing);
public sealed record FundingDashboard(List<FundingEntry> Entries, List<FundingRow> Rows,
    List<FundingPair> Connections, List<FundingLog> History, DateTime Now, decimal Goal,
    IReadOnlyDictionary<int, ExternalFundingDecision> External)
{
    // Reconstruct inclusion changes on the decision date. A dispute removes its then-current
    // contribution. Resolution restores only the remaining portion, even after multiple refunds.
    public static IEnumerable<FundingChange> Movements(FundingCase f, IEnumerable<FundingLog> history)
    {
        long included = 0, balance = f.AmountPaisa;
        foreach (var e in history.OrderBy(x => x.EventId))
        {
            var before = included;
            switch (e.Action)
            {
                case FundingCase.PartialRefund:
                    balance -= e.Paisa ?? 0;
                    included = balance;
                    break;
                case FundingCase.ConfirmedAction:
                case FundingCase.Upheld:
                    included = balance;
                    break;
                case FundingCase.DisputeOpened:
                case "Simulated full refund recorded":
                case "Simulated reversal recorded":
                    included = 0;
                    break;
            }
            if (before != included) yield return new(DhakaTime.ToDhakaDate(e.AtUtc), (included - before) / 100m);
        }
    }

    public List<FundingPeriod> Trend(string? period)
    {
        int months = period switch { "year" => 12, "quarter" => 3, _ => 1 };
        var today = DhakaTime.ToDhakaDate(Now);
        var start = new DateOnly(today.Year, 1 + (today.Month - 1) / months * months, 1).AddMonths(-5 * months);
        var byCase = History.ToLookup(x => x.CaseId);
        var changes = Entries.SelectMany(x => Movements(x.Case, byCase[x.Case.Id])).ToList();
        decimal total = changes.Where(x => x.Day < start).Sum(x => x.Amount);
        var result = new List<FundingPeriod>();
        for (var i = 0; i < 6; i++)
        {
            var next = start.AddMonths(months);
            var movement = changes.Where(x => x.Day >= start && x.Day < next).Sum(x => x.Amount);
            total += movement;
            result.Add(new(start, movement, total));
            start = next;
        }
        return result;
    }
}
