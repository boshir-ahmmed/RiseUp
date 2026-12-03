using RiseUp.Framework;
using FluentValidation;
using RiseUp.Entities.Common;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Pitching;

public sealed record AskDto(decimal AmountBdt, FundingInstrument Instrument, decimal ValuationBdt, int DiscountPercent, int RunwayMonths, decimal MinTicketBdt, IReadOnlyList<FundsItem> UseOfFunds)
{
    public string InstrumentLabel => Instrument switch { FundingInstrument.Equity => "Equity (priced round)", FundingInstrument.Safe => "SAFE", FundingInstrument.ConvertibleNote => "Convertible note", _ => "Revenue share" };
    public string Terms => Instrument switch
    {
        FundingInstrument.Equity => ValuationBdt > 0 ? $"{Taka.Format(ValuationBdt)} pre-money" : "valuation on request",
        FundingInstrument.RevenueShare => "revenue share",
        _ => $"{DiscountPercent}% discount{(ValuationBdt > 0 ? $" · {Taka.Format(ValuationBdt)} cap" : " · uncapped")}",
    };
}
