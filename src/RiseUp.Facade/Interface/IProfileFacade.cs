using System.Text.RegularExpressions;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Profiles;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Profiles;

public interface IProfileFacade
{
    Task<Result<TeamMemberProfileDto>> GetTeamMemberAsync(Actor viewer, int teamAccountId, CancellationToken ct = default);
    Task<Result<FounderProfileDto>> GetFounderAsync(Actor viewer, int startupId, CancellationToken ct = default);
    Task<Result<PhoneStatus>> PhoneAsync(Actor actor, CancellationToken ct);
    Task<Result> RequestCodeAsync(Actor actor, string? number, CancellationToken ct);
    Task<Result> ConfirmCodeAsync(Actor actor, string? code, CancellationToken ct);
    Task<Result<ProfessionalProfile>> ProfessionalAsync(Actor actor, CancellationToken ct);
    Task<Result> SaveProfessionalAsync(Actor actor, ProfessionalProfile details, CancellationToken ct);
    Task<ShellDto> GetShellAsync(Actor actor, CancellationToken ct = default);
    Task<Result> SetPhoneSharingAsync(Actor actor, bool share, CancellationToken ct);
    Task<Result<MyProfileDto>> GetMineAsync(Actor actor, CancellationToken ct = default);
    Task<Result> UpdateAsync(Actor actor, UpdateProfileRequest request, CancellationToken ct = default);
    Task<Result> UpdateFounderLegalNameAsync(Actor actor, string name, CancellationToken ct);
    Task<Result> SetPublicNameAsync(Actor actor, string? name, CancellationToken ct = default);
    Task<Result> SetLogoAsync(Actor actor, UploadedFile file, CancellationToken ct = default);
    Task<Result> RemoveLogoAsync(Actor actor, CancellationToken ct = default);
    Task<Result> SetPhotoAsync(Actor actor, UploadedFile file, CancellationToken ct = default);
    Task<Result> RemovePhotoAsync(Actor actor, CancellationToken ct = default);
    Task<Result> SetCoverAsync(Actor actor, UploadedFile file, CancellationToken ct = default);
    Task<Result> RemoveCoverAsync(Actor actor, CancellationToken ct = default);
    Task<Result> SetStartupImageAsync(Actor actor, MediaKind kind, UploadedFile file, CancellationToken ct = default);
    Task<Result> RemoveStartupImageAsync(Actor actor, MediaKind kind, CancellationToken ct = default);
    Task<Result> CancelNameChangeAsync(Actor actor, CancellationToken ct = default);
    Task<IReadOnlyList<NameChangeDto>> ListNameChangesAsync(Actor admin, CancellationToken ct = default);
    Task<Result> DecideNameChangeAsync(Actor admin, int requestId, bool approve, string? reason, CancellationToken ct = default);
}
