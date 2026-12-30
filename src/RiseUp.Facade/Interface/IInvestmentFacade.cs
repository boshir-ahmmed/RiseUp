using RiseUp.Entities.Connections;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Investments;

public sealed record InvestmentUpdate(int Id, decimal AmountBdt, DateOnly AsOf, InvestmentDecision Decision, bool ProposedByMe, bool HasEvidence, bool MyPublicationConsent = false, bool MyAmountConsent = false);
public sealed record InvestmentRoom(int StartupId, string Startup, int InvestorId, string Investor, InvestmentUpdate? Latest, InvestmentUpdate? Published,
    SharingState? Sharing = null);

public readonly record struct SharingChoice(bool Saved, bool List, bool Amount);
public sealed record SharingState(SharingChoice Mine, SharingChoice Other, bool Listed)
{
    public bool AmountVisible => Listed && Mine.Amount && Other.Amount;
}

public interface IInvestmentFacade
{
    Task<Result<InvestmentRoom>> GetAsync(Actor actor, int startupId, int investorId, CancellationToken ct);
    Task<Result> ProposeAsync(Actor actor, int startupId, int investorId, int previousId, decimal amount, DateOnly asOf, UploadedFile? file, CancellationToken ct);
    Task<Result> DecideAsync(Actor actor, int startupId, int investorId, int revisionId, bool publish, bool reviewed, CancellationToken ct);
    Task<Result> PublicationConsentAsync(Actor actor, int startupId, int investorId, int revisionId, bool publish, bool showAmount, CancellationToken ct);
    Task<Result<Stream>> OpenEvidenceAsync(Actor actor, int startupId, int investorId, int revisionId, CancellationToken ct);
    Task<IReadOnlyList<PublishedInvestment>> ForStartupAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<PublishedInvestment>> ForInvestorAsync(int id, CancellationToken ct);
}
