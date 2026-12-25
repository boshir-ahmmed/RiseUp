using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Verification;

public sealed partial class ProfileEvidenceFacade(IProfileEvidenceRepository evidence, IStartupRepository startups, IInvestorRepository investors, ITeamAccountRepository team,
    IUnitOfWork uow, IClock clock, IFileStorage storage, IMalwareScanner scanner, ActivityRecorder activity, IPdfPageRenderer pdfPages,
    IBusinessFieldProtection fieldProtection) : IProfileEvidenceFacade
{
    private static bool Reviewer(Actor actor) => actor.AccountId.HasValue &&
        (actor.IsAdmin(AdminRole.VerificationAdmin) || actor.IsAdmin(AdminRole.SuperAdmin));

    public async Task<IReadOnlyList<ProfileEvidence>> ListAsync(Actor actor, CancellationToken ct)
    {
        if (Reviewer(actor))
        {
            var queue = await evidence.ListAsync(null, null, ct);
            return queue.Where(e => e.AccountId != actor.AccountId).Select(e => e.ForReview()).ToList();
        }
        if (actor.IsFounder && actor.StartupId is int startupId)
        {
            var startup = await startups.GetByIdAsync(startupId, ct);
            if (startup is null || startup.IsDeleted || startup.IsSuspended || startup.OwnerAccountId != actor.AccountId) return [];
            await EnsureChecklistAsync(actor, startupId, ct);
            return (await evidence.ListAsync(null, startupId, ct)).Select(e => e.AccountId == actor.AccountId ? e :
                new ProfileEvidence { Id = e.Id, Version = e.Version, StartupId = startupId, Label = e.Label, Required = e.Required,
                    AwaitingReview = false, DocumentType = e.DocumentType, LegalStructure = e.LegalStructure }).ToList();
        }
        if (actor.IsTeamMember) return await evidence.ListForTeamAsync(actor.TeamAccountId!.Value, ct);
        return actor.AccountId.HasValue ? (await evidence.ListAsync(actor.AccountId, null, ct)).Where(e => e.StartupId is null).ToList() : [];
    }

    // Queue in the same commit as the replacement. A renewal may still rely on the previous approval.
    private async Task QueueReplacedAsync(ProfileEvidence item, string? previous, string? approved, CancellationToken ct)
    {
        foreach (var key in new[] { previous, approved }.OfType<string>().Distinct())
            if (key != item.StorageKey && key != item.ApprovedStorageKey)
                await evidence.QueueRemovalAsync(key, ct);
    }

    public async Task<Result> SubmitAsync(Actor actor, int? id, string label, string? referenceUrl, UploadedFile? file, CancellationToken ct)
    {
        if (!actor.IsFounder && !actor.IsInvestor && !actor.IsTeamMember) return Result.Failure(Guard.Forbidden());
        var account = actor.AccountId;
        if (string.IsNullOrWhiteSpace(label) || label.Length > 150 || (!string.IsNullOrWhiteSpace(referenceUrl) && !Profiles.ProfessionalProfile.SafeLink(referenceUrl)))
            return Result.Failure(ErrorCodes.Validation, "Enter a label up to 150 characters and a valid public reference URL.");
        if (file is null && string.IsNullOrWhiteSpace(referenceUrl)) return Result.Failure(ErrorCodes.Validation, "Upload evidence or provide an official reference link.");
        var item = id.HasValue ? await evidence.GetByIdAsync(id.Value, ct) : null;
        if (id.HasValue && (item is null || (item.StartupId.HasValue
            ? !actor.IsFounder || item.StartupId != actor.StartupId || (await startups.GetByIdAsync(item.StartupId.Value, ct))?.OwnerAccountId != account
            : item.AccountId != account || item.TeamAccountId != actor.TeamAccountId))) return Result.Failure(Guard.Forbidden());
        if (item?.SubmittedDetails != null || item?.DraftDetails != null)
            return Result.Failure(ErrorCodes.Validation, "Use the business verification form for this check.");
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
            if (startup is null || startup.IsSuspended || startup.IsDeleted || startup.OwnerAccountId != account) return Result.Failure(Guard.Forbidden());
            if (item.LegalStructure != startup.LegalStructure && id.HasValue)
                return Result.Failure(ErrorCodes.Validation, "Use the checklist for your current legal structure. Historical evidence cannot be reassigned.");
            if (item.AccountId != account) item.Approved = false;
            item.AccountId = account;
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
            if (investor is null || investor.IsDeleted || investor.IsSuspended || investor.AccountId != account || item.InvestorId != investor.Id)
                return Result.Failure(Guard.Forbidden());
            if (id.HasValue && await evidence.HasNewerAffiliationAsync(investor.Id, item.Id, ct))
                return Result.Failure(ErrorCodes.Conflict, "Use the latest affiliation to submit a correction.");
            // Even same-label resubmissions must conflict with a concurrent review.
            investor.Version = Guid.NewGuid();
            item.Version = Guid.NewGuid();
            investor.Affiliation = label.Trim();
            investor.AffiliationVerified = false;
        }
        var previous = item.StorageKey;
        var approved = item.ApprovedStorageKey;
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
        await QueueReplacedAsync(item, previous, approved, ct);
        return await SaveAsync("Evidence submitted for manual review.", ct);
    }

    public async Task<Result> AddRequirementAsync(Actor actor, int startupId, string label, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended || startup.OwnerAccountId == actor.AccountId || startup.LegalStructure == LegalStructure.Unregistered || string.IsNullOrWhiteSpace(label) || label.Length > 150)
            return Result.Failure(ErrorCodes.Validation, "Choose a registered startup and a required document label.");
        if ((await evidence.ListAsync(null, startupId, ct)).Any(e => e.Required && e.LegalStructure == startup.LegalStructure && e.Label.Equals(label.Trim(), StringComparison.OrdinalIgnoreCase)))
            return Result.Failure(ErrorCodes.Conflict, "This requirement already exists.");
        await evidence.AddAsync(new ProfileEvidence { AccountId = startup.OwnerAccountId, StartupId = startupId, Label = label.Trim(), Required = true, AwaitingReview = false, LegalStructure = startup.LegalStructure }, ct);
        startup.BusinessChecklistFingerprint = null;
        await activity.NotifyAccountAsync(startup.OwnerAccountId, "A new business check needs your attention.", "/profile-evidence", ct);
        await activity.AuditAsync(actor, "Business checklist requirement added", $"startup:{startupId}", label, ct: ct);
        return await SaveAsync("Required document added to the checklist.", ct);
    }

    private async Task<bool> CanReviewTeamAsync(int id, CancellationToken ct)
    {
        var member = await team.GetByIdAsync(id, ct);
        return member is { Status: TeamAccountStatus.Active } &&
            await startups.GetByIdAsync(member.StartupId, ct) is { IsDeleted: false, IsSuspended: false };
    }

    public async Task<Result<Stream>> OpenAsync(Actor actor, int id, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Guard.Forbidden();
        var item = await evidence.GetByIdAsync(id, ct);
        if (item?.StorageKey is null || item.AccountId == actor.AccountId) return Guard.NotFound("Evidence");
        if (item.StartupId is int sid)
        {
            var startup = await startups.GetByIdAsync(sid, ct);
            if (startup is not { IsDeleted: false, IsSuspended: false } || startup.OwnerAccountId == actor.AccountId ||
                startup.OwnerAccountId != item.AccountId || startup.LegalStructure != item.LegalStructure) return Guard.NotFound("Evidence");
        }
        if (item.InvestorId is int iid && (await investors.GetByIdAsync(iid, ct) is not { IsDeleted: false, IsSuspended: false } investor ||
            investor.AccountId != item.AccountId || await evidence.HasNewerAffiliationAsync(iid, id, ct))) return Guard.NotFound("Evidence");
        if (item.TeamAccountId is int tid && !await CanReviewTeamAsync(tid, ct)) return Guard.NotFound("Evidence");
        var input = await storage.OpenAsync(item.StorageKey, ct);
        if (input is null) return Guard.NotFound("Evidence file");
        if (await scanner.ScanAsync(input, ct) != ScanVerdict.Clean)
        { await input.DisposeAsync(); return new Error(ErrorCodes.UploadPendingScan, "This evidence must pass a clean scan before review."); }
        input.Position = 0;
        item.OpenedByAccountId = actor.AccountId;
        await activity.AuditAsync(actor, "Profile evidence opened", $"evidence:{id}", "manual review", true, ct);
        try { await uow.SaveChangesAsync(ct); }
        catch { await input.DisposeAsync(); throw; }
        return Result.Success(input);
    }

    public async Task<Result> ReviewAsync(Actor actor, int id, bool approve, bool required, DateOnly? expires, string note, CancellationToken ct, BusinessReviewInput? business = null, Guid? version = null)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var item = await evidence.GetByIdAsync(id, ct);
        if (item is null) return Result.Failure(Guard.NotFound("Evidence"));
        if (item.SubmittedDetails != null || item.DraftDetails != null)
            return Result.Failure(ErrorCodes.Validation, "Use the field comparison for this submission.");
        if (item.AccountId == actor.AccountId) return Result.Failure(Guard.Forbidden("You cannot review your own evidence."));
        if (item.TeamAccountId is int tid && !await CanReviewTeamAsync(tid, ct)) return Result.Failure(Guard.NotFound("Evidence"));
        var investor = item.InvestorId is int iid ? await investors.GetByIdAsync(iid, ct) : null;
        if (item.InvestorId.HasValue)
        {
            if (investor is null || investor.IsDeleted || investor.IsSuspended || investor.AccountId != item.AccountId)
                return Result.Failure(Guard.NotFound("Evidence"));
            if (!item.AwaitingReview || version != item.Version || investor.Affiliation != item.Label ||
                await evidence.HasNewerAffiliationAsync(investor.Id, id, ct))
                return Result.Failure(ErrorCodes.Conflict, "This affiliation changed or was already reviewed. Reload the latest submission.");
        }
        var startup = item.StartupId is int sid ? await startups.GetByIdAsync(sid, ct) : null;
        if (startup is not null)
        {
            if (startup.IsDeleted || startup.IsSuspended || startup.OwnerAccountId == actor.AccountId || item.AccountId != startup.OwnerAccountId || item.LegalStructure != startup.LegalStructure)
                return Result.Failure(ErrorCodes.Conflict, "Review the current, active startup's checklist.");
            if (required != item.Required) return Result.Failure(ErrorCodes.Validation, "Document review cannot change checklist requirements. Add requirements separately and confirm the complete checklist.");
            if (approve && (business?.NameMatches != true || string.IsNullOrWhiteSpace(business.SourceChecked) || business.SourceChecked.Trim().Length is < 5 or > 500))
                return Result.Failure(ErrorCodes.Validation, "Confirm that the evidence matches the startup's current legal name and record the official source or visual check (5–500 characters).");
        }
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length is < 5 or > 1000) return Result.Failure(ErrorCodes.Validation, "Record the source checked and review outcome (5–1000 characters).");
        if (approve && ((item.StorageKey is null && item.ReferenceUrl is null) || (item.StorageKey != null && item.OpenedByAccountId != actor.AccountId)))
            return Result.Failure(ErrorCodes.Validation, "Open the evidence and verify the official reference before approval.");
        if (approve && item.DocumentType == BusinessDocumentType.TradeLicence && expires is null)
            return Result.Failure(ErrorCodes.Validation, "Record the trade licence's printed valid-until date.");
        if (expires?.Year > 2100) return Result.Failure(ErrorCodes.Validation, "Enter a valid expiry year up to 2100, or leave it blank for a non-expiring document.");
        if (approve && expires.HasValue && expires < DhakaTime.ToDhakaDate(clock.UtcNow)) return Result.Failure(ErrorCodes.Validation, "Approve a current document.");
        var previous = item.StorageKey;
        var approved = item.ApprovedStorageKey;
        item.AwaitingReview = false;
        item.ReviewedAtUtc = clock.UtcNow;
        if (approve)
        {
            item.Approved = true;
            item.ApprovedAtUtc = clock.UtcNow;
            if (startup is not null)
            {
                item.ApprovedLegalName = BusinessChecklist.LegalName(startup.Name);
                item.RegistrySource = business!.SourceChecked.Trim();
            }
            item.ApprovedStorageKey = item.StorageKey;
            item.ApprovedReferenceUrl = item.ReferenceUrl;
            item.ExpiresAtUtc = expires.HasValue ? DhakaTime.FromDhaka(expires.Value.AddDays(1).ToDateTime(TimeOnly.MinValue)) : null;
        }
        else if (item.StartupId is null) item.Approved = false;
        if (item.StartupId is null) item.Required = false;
        item.ReviewerAccountId = actor.AccountId;
        item.ReviewNote = note.Trim();

        if (investor is not null)
        {
            investor.Version = Guid.NewGuid();
            investor.AffiliationVerified = approve;
            await activity.NotifyAccountAsync(investor.AccountId, approve ? "Your investor affiliation was approved." :
                "Your affiliation needs a correction. Review the feedback before resubmitting.", "/profile-evidence", ct);
        }
        if (item.TeamAccountId is int memberId)
        {
            var records = (await evidence.ListForTeamAsync(memberId, ct)).GroupBy(e => e.Label == "Selfie" ? "Selfie" : "Identity").Select(g => g.OrderByDescending(e => e.Id).First()).ToList();
            var member = await team.GetByIdAsync(memberId, ct);
            if (member is not null) member.IdentityVerifiedUntilUtc = records.Count == 2 && records.All(e => e.Approved && (e.ExpiresAtUtc == null || e.ExpiresAtUtc > clock.UtcNow))
                ? records.Select(e => e.ExpiresAtUtc ?? clock.UtcNow.AddYears(1)).Append(clock.UtcNow.AddYears(1)).Min() : null;
        }
        await AuditEvidenceAsync(actor, "Profile evidence reviewed", $"evidence:{id}", $"{(approve ? "Approved" : "Changes requested")}: {note}; source: {business?.SourceChecked}; legal name: {startup?.Name}", ct);
        await QueueReplacedAsync(item, previous, approved, ct);
        return await SaveAsync("Review saved.", ct);
    }

    private async Task<Result> SaveAsync(string message, CancellationToken ct)
    {
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "The record changed. Refresh and review again."); }
        return Result.Success(message);
    }
}
