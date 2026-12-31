using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Facade.Investments;
using RiseUp.Framework.Time;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Web.UI.Infrastructure;

public static class FundingText
{
    public static string Party(FundingRow row, Actor actor) =>
        actor.IsAnyAdmin ? $"{row.Entry.Pair.Investor} → {row.Case.Beneficiary}" :
        actor.IsFounder ? row.Entry.Pair.Investor : row.Case.Beneficiary;

    public static string Tone(FundingRow row) =>
        row.Issue ? "issue" : row.MyTurn ? "todo" : row.Case.Stage == Confirmed ? "ok" : row.Finished ? "" : "wait";

    public static string Day(DateTime utc) => DhakaTime.ToDhaka(utc).ToString("d MMM yyyy");

    public static string Label(FundingStatus stage) => stage switch
    {
        Terms => "Awaiting founder", Choose => "Choose method", GatewayPending => "Checking payment",
        GatewayFailed => "Declined or cancelled", TestValidated => "Test validated", BankProof => "Proof needed",
        Deposit => "Check deposit", Review => "Finance review", CorrectFounder => "Replace credit advice",
        CorrectInvestor => "Replace receipt", Hold => "On hold", InvestorTotal => "Investor confirmation",
        Disputed => "Disputed", Appealed => "Appeal in review", Reversed => "Reversed", Refunded => "Refunded",
        FounderTotal => "Founder confirmation", Confirmed => "Confirmed", Closed => "Closed", _ => "Pending"
    };
}
