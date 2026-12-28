using RiseUp.Entities.Connections;
using static RiseUp.Entities.Connections.FundingStatus;

namespace RiseUp.Web.UI.Infrastructure;

public static class FundingText
{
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
