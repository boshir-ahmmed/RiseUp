using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;
namespace RiseUp.Facade.Verification;

public sealed record BusinessVerification(int Required, int Approved, int InGrace)
{
    public decimal? Percentage => Required == 0 ? null : decimal.Round(100m * Approved / Required, 2, MidpointRounding.ToZero);
}
public interface IProfileEvidenceFacade
{
    Task<IReadOnlyList<ProfileEvidence>> ListAsync(Actor actor, CancellationToken ct);
    Task<BusinessVerification?> BusinessStatusAsync(int startupId, CancellationToken ct);
    Task<Result> SubmitAsync(Actor actor, int? id, string label, string? referenceUrl, UploadedFile? file, CancellationToken ct);
    Task<Result> AddRequirementAsync(Actor actor, int startupId, string label, CancellationToken ct);
    Task<Result<Stream>> OpenAsync(Actor actor, int id, CancellationToken ct);
    Task<Result> ReviewAsync(Actor actor, int id, bool approve, bool required, DateOnly? expires, string note, CancellationToken ct);
}
