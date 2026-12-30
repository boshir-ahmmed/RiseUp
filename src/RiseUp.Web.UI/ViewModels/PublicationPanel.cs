using RiseUp.Facade.Investments;

namespace RiseUp.Web.UI.ViewModels;

public sealed record PublicationPanel(SharingState Choices, string Action, bool IsInvestor, int StartupId, int InvestorId,
    Guid? FundingVersion = null);
