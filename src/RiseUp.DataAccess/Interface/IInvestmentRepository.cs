using RiseUp.Entities.Connections;

namespace RiseUp.Entities.Abstractions;

public interface IInvestmentRepository : IRepository<InvestmentRevision>
{
    Task<List<int>> PublicationRespondentsAsync(int revisionId, CancellationToken ct);
    Task<InvestmentRevision?> LatestAsync(int connectionId, bool confirmedOnly, CancellationToken ct);
    Task<IReadOnlyList<PublishedInvestment>> ListPublishedAsync(int? startupId, int? investorId, DateTime now, CancellationToken ct);
}
