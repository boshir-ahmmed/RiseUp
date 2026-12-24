using FluentValidation;
using RiseUp.Entities.Common;
using RiseUp.Framework.Constants;

namespace RiseUp.Facade.Pitching;

public sealed record AskInput(decimal AmountBdt, FundingInstrument Instrument, decimal ValuationBdt, int DiscountPercent, int RunwayMonths, decimal MinTicketBdt, IReadOnlyList<FundsItem> UseOfFunds, bool UpdateStartupGoal = false);
