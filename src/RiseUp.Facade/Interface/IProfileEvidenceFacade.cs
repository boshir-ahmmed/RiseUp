using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;
namespace RiseUp.Facade.Verification;

public sealed record BusinessDocumentCheck(string Label, string Status, DateTime? CheckedAtUtc, DateTime? ExpiresAtUtc);
public sealed record BusinessReviewInput(bool NameMatches, string SourceChecked);
public sealed record BusinessVerification(int Required, int Approved, int InGrace, bool ChecklistConfirmed = true,
    IReadOnlyList<BusinessDocumentCheck>? Documents = null, bool FounderVerified = false,
    BusinessDocumentType? RegistrationProof = null)
{
    public decimal? Percentage => !ChecklistConfirmed || Required == 0 ? null : decimal.Round(100m * Approved / Required, 2, MidpointRounding.ToZero);
    public string Status => InGrace > 0 || Documents?.Any(d => d.Status == "Expired") == true ? "Renewal needed" :
        Complete ? "Business verified" : !ChecklistConfirmed ? "Scope under review" :
        Approved == Required && !FounderVerified ? "Founder identity pending" : "In progress";
    public bool Complete => InGrace == 0 && ChecklistConfirmed && Required > 0 && Approved == Required && FounderVerified;
}
public interface IProfileEvidenceFacade
{
    Task<BusinessCase?> BusinessCaseAsync(Actor actor, int id, CancellationToken ct);
    Task<Result> RequireVatAsync(Actor actor, int startupId, CancellationToken ct);
    Task<Result> SaveBusinessAsync(Actor actor, int id, BusinessEntry entry, CancellationToken ct);
    Task<Result> DecideBusinessAsync(Actor actor, int id, BusinessReview review, CancellationToken ct);
    Task<Result> EnsureChecklistAsync(Actor actor, int startupId, CancellationToken ct);
    Task<Result> ConfirmChecklistAsync(Actor actor, int startupId, string note, string scopeFingerprint, CancellationToken ct);
    Task InvalidateBusinessIdentityAsync(int startupId, CancellationToken ct);
    Task<IReadOnlyDictionary<int, string>> StartupNamesAsync(Actor actor, CancellationToken ct);
    Task<Result<RiseUp.Entities.Abstractions.PdfPagePreview>> PreviewAsync(Actor actor, int id, int page, CancellationToken ct);
    Task<IReadOnlyList<ProfileEvidence>> ListAsync(Actor actor, CancellationToken ct);
    Task<BusinessVerification?> BusinessStatusAsync(int startupId, CancellationToken ct);
    Task<Result> SubmitAsync(Actor actor, int? id, string label, string? referenceUrl, UploadedFile? file, CancellationToken ct);
    Task<Result> RetireRequirementAsync(Actor actor, int id, string reason, CancellationToken ct);
    Task<Result> AddRequirementAsync(Actor actor, int startupId, string label, CancellationToken ct);
    Task<Result<Stream>> OpenAsync(Actor actor, int id, CancellationToken ct);
    Task<Result> ReviewAsync(Actor actor, int id, bool approve, bool required, DateOnly? expires, string note, CancellationToken ct, BusinessReviewInput? business = null, Guid? version = null);
}
