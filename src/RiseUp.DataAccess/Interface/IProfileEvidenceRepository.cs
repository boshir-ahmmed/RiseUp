using RiseUp.Entities.Governance;
using RiseUp.Entities.Verification;
namespace RiseUp.Entities.Abstractions;

public interface IProfileEvidenceRepository : IRepository<ProfileEvidence>
{
    Task<bool> HasNewerAffiliationAsync(int investorId, int id, CancellationToken ct);
    Task QueueRemovalAsync(string key, CancellationToken ct);
    Task<IReadOnlyList<OutboxEvent>> PendingRemovalsAsync(CancellationToken ct);
    Task<IReadOnlyList<ProfileEvidence>> ListDeletedSubjectsAsync(CancellationToken ct);
    Task<IReadOnlyList<ProfileEvidence>> ListForTeamAsync(int teamAccountId, CancellationToken ct);
    Task<IReadOnlyList<ProfileEvidence>> ListAsync(int? accountId, int? startupId, CancellationToken ct);
}
