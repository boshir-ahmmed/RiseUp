using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Verification;

public sealed class ProfileEvidenceFacade(IProfileEvidenceRepository evidence, IStartupRepository startups, IInvestorRepository investors, ITeamAccountRepository team,
    IUnitOfWork uow, IClock clock, IFileStorage storage, IMalwareScanner scanner, ActivityRecorder activity) : IProfileEvidenceFacade
{
    private static bool Reviewer(Actor actor) => actor.AccountId.HasValue &&
        (actor.IsAdmin(AdminRole.VerificationAdmin) || actor.IsAdmin(AdminRole.SuperAdmin));

    public Task<IReadOnlyList<ProfileEvidence>> ListAsync(Actor actor, CancellationToken ct) =>
        actor.IsTeamMember ? evidence.ListForTeamAsync(actor.TeamAccountId!.Value, ct) : Reviewer(actor) ? evidence.ListAsync(null, null, ct) : actor.AccountId.HasValue
            ? evidence.ListAsync(actor.AccountId, null, ct) : Task.FromResult<IReadOnlyList<ProfileEvidence>>([]);

    public async Task<BusinessVerification?> BusinessStatusAsync(int startupId, CancellationToken ct)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.LegalStructure == LegalStructure.Unregistered) return null;
        var required = (await evidence.ListAsync(null, startupId, ct)).Where(e => e.Required && e.LegalStructure == startup.LegalStructure).ToList();
        var counted = required.Where(e => e.Approved && (e.ExpiresAtUtc == null || e.ExpiresAtUtc.Value.AddDays(14) > clock.UtcNow)).ToList();
        return new(required.Count, counted.Count, counted.Count(e => e.ExpiresAtUtc <= clock.UtcNow));
    }

    public async Task<Result> SubmitAsync(Actor actor, int? id, string label, string? referenceUrl, UploadedFile? file, CancellationToken ct)
    {
        if (!actor.IsFounder && !actor.IsInvestor && !actor.IsTeamMember) return Result.Failure(Guard.Forbidden());
        var account = actor.AccountId;
        if (string.IsNullOrWhiteSpace(label) || label.Length > 150 || (!string.IsNullOrWhiteSpace(referenceUrl) && !Profiles.ProfessionalProfile.SafeLink(referenceUrl)))
            return Result.Failure(ErrorCodes.Validation, "Enter a label up to 150 characters and a valid public reference URL.");
        if (file is null && string.IsNullOrWhiteSpace(referenceUrl)) return Result.Failure(ErrorCodes.Validation, "Upload evidence or provide an official reference link.");
        var item = id.HasValue ? await evidence.GetByIdAsync(id.Value, ct) : null;
        if (id.HasValue && (item is null || item.AccountId != account || item.TeamAccountId != actor.TeamAccountId)) return Result.Failure(Guard.Forbidden());
        if (file is not null)
        {
            if (file.SizeBytes is <= 0 or > 10485760) return Result.Failure(ErrorCodes.Validation, "Evidence is limited to 10 MB.");
            await using var input = await storage.OpenAsync(file.StorageKey, ct);
            if (input is null || await scanner.ScanAsync(input, ct) != ScanVerdict.Clean) return Result.Failure(ErrorCodes.UploadPendingScan, "The scanner must clear the evidence.");
        }
        item ??= new ProfileEvidence { AccountId = account, StartupId = actor.StartupId, InvestorId = actor.InvestorId, TeamAccountId = actor.TeamAccountId };
        if (actor.IsFounder)
        {
            var startup = await startups.GetByIdAsync(actor.StartupId!.Value, ct);
            if (startup is null || startup.OwnerAccountId != account) return Result.Failure(Guard.Forbidden());
            if (item.Required && item.LegalStructure != startup.LegalStructure)
                return Result.Failure(ErrorCodes.Validation, "Ask RiseUp to create the checklist for your current legal structure.");
            item.LegalStructure = startup.LegalStructure;
        }
        else if (actor.IsTeamMember)
        {
            var member = await team.GetByIdAsync(actor.TeamAccountId!.Value, ct);
            if (member is not { Status: TeamAccountStatus.Active } || label is not ("NID" or "Passport" or "Selfie") || file is null)
                return Result.Failure(ErrorCodes.Validation, "Upload a government ID (NID or Passport) and a separate Selfie.");
            item.StartupId = null;
            member.IdentityVerifiedUntilUtc = null;
        }
        else
        {
            var investor = await investors.GetByIdAsync(actor.InvestorId!.Value, ct);
            if (investor is null || investor.AccountId != account) return Result.Failure(Guard.Forbidden());
            investor.Affiliation = label.Trim();
            investor.AffiliationVerified = false;
        }
        if (!item.Required) item.Label = label.Trim();
        item.ReferenceUrl = referenceUrl?.Trim();
        item.StorageKey = file?.StorageKey ?? item.StorageKey;
        item.FileName = file?.FileName ?? item.FileName;
        if (!actor.IsFounder) item.Approved = false;
        item.AwaitingReview = true;
        item.OpenedByAccountId = null;
        item.ReviewerAccountId = null;
        item.ReviewNote = null;
        if (!id.HasValue) await evidence.AddAsync(item, ct);
        return await SaveAsync("Evidence submitted for manual review.", ct);
    }

    public async Task<Result> AddRequirementAsync(Actor actor, int startupId, string label, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.LegalStructure == LegalStructure.Unregistered || string.IsNullOrWhiteSpace(label) || label.Length > 150)
            return Result.Failure(ErrorCodes.Validation, "Choose a registered startup and a required document label.");
        if ((await evidence.ListAsync(null, startupId, ct)).Any(e => e.Required && e.LegalStructure == startup.LegalStructure && e.Label.Equals(label.Trim(), StringComparison.OrdinalIgnoreCase)))
            return Result.Failure(ErrorCodes.Conflict, "This requirement already exists.");
        await evidence.AddAsync(new ProfileEvidence { AccountId = startup.OwnerAccountId, StartupId = startupId, Label = label.Trim(), Required = true, LegalStructure = startup.LegalStructure }, ct);
        await activity.AuditAsync(actor, "Business checklist requirement added", $"startup:{startupId}", label, ct: ct);
        return await SaveAsync("Required document added to the checklist.", ct);
    }

    public async Task<Result<Stream>> OpenAsync(Actor actor, int id, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Guard.Forbidden();
        var item = await evidence.GetByIdAsync(id, ct);
        if (item?.StorageKey is null) return Guard.NotFound("Evidence");
        var input = await storage.OpenAsync(item.StorageKey, ct);
        if (input is null) return Guard.NotFound("Evidence file");
        item.OpenedByAccountId = actor.AccountId;
        await activity.AuditAsync(actor, "Profile evidence opened", $"evidence:{id}", "manual review", ct: ct);
        try { await uow.SaveChangesAsync(ct); }
        catch { await input.DisposeAsync(); throw; }
        return Result.Success(input);
    }

    public async Task<Result> ReviewAsync(Actor actor, int id, bool approve, bool required, DateOnly? expires, string note, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var item = await evidence.GetByIdAsync(id, ct);
        if (item is null) return Result.Failure(Guard.NotFound("Evidence"));
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length is < 5 or > 1000) return Result.Failure(ErrorCodes.Validation, "Record the source checked and review outcome (5–1000 characters).");
        if (approve && ((item.StorageKey is null && item.ReferenceUrl is null) || (item.StorageKey != null && item.OpenedByAccountId != actor.AccountId)))
            return Result.Failure(ErrorCodes.Validation, "Open the evidence and verify the official reference before approval.");
        if (approve && expires.HasValue && expires < DhakaTime.ToDhakaDate(clock.UtcNow)) return Result.Failure(ErrorCodes.Validation, "Approve a current document.");
        item.AwaitingReview = false;
        if (approve)
        {
            item.Approved = true;
            item.ApprovedStorageKey = item.StorageKey;
            item.ApprovedReferenceUrl = item.ReferenceUrl;
            item.ExpiresAtUtc = expires.HasValue ? DhakaTime.FromDhaka(expires.Value.AddDays(1).ToDateTime(TimeOnly.MinValue)) : null;
        }
        else if (item.StartupId is null) item.Approved = false;
        item.Required = item.StartupId.HasValue && required;
        item.ReviewerAccountId = actor.AccountId;
        item.ReviewNote = note.Trim();

        if (item.InvestorId is int investorId)
        {
            var investor = await investors.GetByIdAsync(investorId, ct);
            if (investor?.Affiliation != item.Label) return Result.Failure(ErrorCodes.Conflict, "The investor has submitted a different affiliation. Review the current claim.");
            investor.AffiliationVerified = approve;
        }
        if (item.TeamAccountId is int memberId)
        {
            var records = (await evidence.ListForTeamAsync(memberId, ct)).GroupBy(e => e.Label == "Selfie" ? "Selfie" : "Identity").Select(g => g.OrderByDescending(e => e.Id).First()).ToList();
            var member = await team.GetByIdAsync(memberId, ct);
            if (member is not null) member.IdentityVerifiedUntilUtc = records.Count == 2 && records.All(e => e.Approved && (e.ExpiresAtUtc == null || e.ExpiresAtUtc > clock.UtcNow))
                ? records.Select(e => e.ExpiresAtUtc ?? clock.UtcNow.AddYears(1)).Append(clock.UtcNow.AddYears(1)).Min() : null;
        }
        await activity.AuditAsync(actor, "Profile evidence reviewed", $"evidence:{id}", note, ct: ct);
        return await SaveAsync("Review saved.", ct);
    }

    private async Task<Result> SaveAsync(string message, CancellationToken ct)
    {
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "The record changed. Refresh and review again."); }
        return Result.Success(message);
    }
}
