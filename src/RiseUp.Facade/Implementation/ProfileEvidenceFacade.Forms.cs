using System.Text.Json;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Verification;

public sealed partial class ProfileEvidenceFacade
{
    public async Task<BusinessCase?> BusinessCaseAsync(Actor actor, int id, CancellationToken ct)
    {
        var reviewer = Reviewer(actor);
        if (!reviewer && !actor.IsFounder) return null;
        var item = await evidence.GetByIdAsync(id, ct);
        if (item is not { StartupId: int sid, Required: true }) return null;
        var startup = await startups.GetByIdAsync(sid, ct);
        if (startup is not { IsDeleted: false, IsSuspended: false } || item.LegalStructure != startup.LegalStructure ||
            (reviewer ? actor.AccountId == startup.OwnerAccountId || item.AccountId != startup.OwnerAccountId :
                actor.StartupId != sid || actor.AccountId != startup.OwnerAccountId)) return null;
        var status = await BusinessStatusAsync(sid, ct);
        if (status is null) return null;
        var rows = (await evidence.ListAsync(null, sid, ct)).Where(e => e.LegalStructure == startup.LegalStructure && e.Required)
            .Select(e => e.AccountId != startup.OwnerAccountId ?
                new ProfileEvidence { Id = e.Id, StartupId = sid, LegalStructure = e.LegalStructure, Required = true,
                    DocumentType = e.DocumentType, Version = e.Version, Label = e.Label, AwaitingReview = false }
                : reviewer ? e.ForReview() : e).OrderBy(e => e.DocumentType).ToArray();
        var current = rows.Single(e => e.Id == id);
        var snapshot = current.DraftDetails ?? current.SubmittedDetails;
        return new BusinessCase(startup.Name, startup.Country, startup.Industry, reviewer, current, rows, status, BusinessChecklist.Fingerprint(startup, rows),
            snapshot is null ? [] : BusinessForms.Read(fieldProtection.Unprotect(id, snapshot)));
    }

    public async Task<Result> RequireVatAsync(Actor actor, int startupId, CancellationToken ct)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended || startup.LegalStructure == LegalStructure.Unregistered ||
            !(Reviewer(actor) && actor.AccountId != startup.OwnerAccountId ||
              actor.IsFounder && actor.AccountId == startup.OwnerAccountId && actor.StartupId == startupId))
            return Result.Failure(Guard.Forbidden());
        var existing = (await evidence.ListAsync(null, startupId, ct)).FirstOrDefault(e =>
            e.LegalStructure == startup.LegalStructure && e.DocumentType == BusinessDocumentType.VatRegistration);
        if (existing?.Required == true) return Result.Failure(ErrorCodes.Conflict, "VAT registration is already on this checklist.");
        if (existing is null)
            await evidence.AddAsync(new ProfileEvidence { AccountId = startup.OwnerAccountId, StartupId = startupId,
                DocumentType = BusinessDocumentType.VatRegistration, Label = BusinessChecklist.Label(BusinessDocumentType.VatRegistration),
                Required = true, LegalStructure = startup.LegalStructure, AwaitingReview = false }, ct);
        else existing.Required = true;
        startup.BusinessChecklistFingerprint = null;
        if (Reviewer(actor))
            await activity.NotifyAccountAsync(startup.OwnerAccountId, "VAT registration was added to your business checklist.", "/profile-evidence", ct);
        await activity.AuditAsync(actor, "VAT registration added", $"startup:{startupId}", "Checklist requires review", true, ct);
        return await SaveAsync("VAT registration added. The reviewer must confirm the updated checklist.", ct);
    }

    public async Task<Result> SaveBusinessAsync(Actor actor, int id, BusinessEntry entry, CancellationToken ct)
    {
        if (!actor.IsFounder || actor.StartupId is not int sid) return Result.Failure(Guard.Forbidden());
        var item = await evidence.GetByIdAsync(id, ct);
        var startup = await startups.GetByIdAsync(sid, ct);
        if (item is not { Required: true } || item.StartupId != sid || startup is not { IsDeleted: false, IsSuspended: false } ||
            startup.OwnerAccountId != actor.AccountId || item.LegalStructure != startup.LegalStructure ||
            startup.LegalStructure == LegalStructure.Unregistered) return Result.Failure(Guard.Forbidden());
        if (item.Version != entry.Version || BusinessForms.IsSubmitted(item) && item.AccountId == actor.AccountId)
            return Result.Failure(ErrorCodes.Conflict, "This check changed or is already under review. Refresh your checklist.");
        var fields = new Dictionary<string, string>(entry.Fields, StringComparer.Ordinal);
        var error = BusinessForms.Validate(BusinessForms.Get(item.DocumentType), fields, DhakaTime.ToDhakaDate(clock.UtcNow), entry.Draft);
        if (error != null) return Result.Failure(ErrorCodes.Validation, error);
        var proof = item.AccountId == actor.AccountId && item.Decision == BusinessDecision.Proof;
        if (!entry.Draft && proof && entry.File is null)
            return Result.Failure(ErrorCodes.Validation, "Attach the requested document to resubmit.");
        if (entry.File is { } file)
        {
            if (!proof || entry.Draft || file.FileName.Length > 200 || file.SizeBytes is <= 0 or > 10485760)
                return Result.Failure(ErrorCodes.Validation, "Only attach a requested PDF or image up to 10 MB when resubmitting.");
            await using var input = await storage.OpenAsync(file.StorageKey, ct);
            if (input is null || await scanner.ScanAsync(input, ct) != ScanVerdict.Clean)
                return Result.Failure(ErrorCodes.UploadPendingScan, "The scanner must clear this document before submission.");
        }
        var previous = item.StorageKey;
        var approved = item.ApprovedStorageKey;
        if (item.AccountId != actor.AccountId)
        {
            item.AccountId = actor.AccountId;
            item.Approved = item.AwaitingReview = false;
            item.ApprovedLegalName = item.SubmittedDetails = item.ApprovedDetails = item.ReviewNote = item.RegistrySource = null;
            item.ApprovedStorageKey = item.ApprovedReferenceUrl = item.StorageKey = item.ReferenceUrl = item.FileName = null;
            item.ApprovedAtUtc = item.ExpiresAtUtc = item.SubmittedAtUtc = item.ReviewedAtUtc = null;
            item.ReviewerAccountId = item.OpenedByAccountId = null;
            item.Decision = BusinessDecision.None;
        }
        if (entry.Draft)
        {
            item.DraftDetails = fieldProtection.Protect(id, JsonSerializer.Serialize(fields));
            await QueueReplacedAsync(item, previous, approved, ct);
            return await SaveAsync("Private draft saved.", ct);
        }
        item.SubmittedDetails = fieldProtection.Protect(id, JsonSerializer.Serialize(fields));
        item.SubmittedAtUtc = clock.UtcNow;
        item.DraftDetails = item.ReferenceUrl = item.ReviewNote = null;
        item.StorageKey = entry.File?.StorageKey;
        item.FileName = entry.File?.FileName;
        item.OpenedByAccountId = item.ReviewerAccountId = null;
        item.Decision = BusinessDecision.None;
        item.AwaitingReview = true;
        await activity.AuditAsync(actor, "Business check submitted", $"evidence:{id}", proof ? "Requested evidence included" : "Details only", true, ct);
        await QueueReplacedAsync(item, previous, approved, ct);
        return await SaveAsync("Submitted for review. We’ll notify you when the reviewer responds.", ct);
    }

    public async Task<Result> DecideBusinessAsync(Actor actor, int id, BusinessReview review, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var item = await evidence.GetByIdAsync(id, ct);
        if (item is not { Required: true, StartupId: int sid, SubmittedDetails: not null } || item.AccountId == actor.AccountId)
            return Result.Failure(Guard.Forbidden());
        var startup = await startups.GetByIdAsync(sid, ct);
        if (startup is not { IsDeleted: false, IsSuspended: false } || startup.OwnerAccountId != item.AccountId ||
            startup.LegalStructure != item.LegalStructure) return Result.Failure(Guard.Forbidden());
        if (!item.AwaitingReview || item.Version != review.Version)
            return Result.Failure(ErrorCodes.Conflict, "The submission changed. Reload the current review.");
        if (review.Decision == BusinessDecision.None || !Enum.IsDefined(review.Decision) ||
            string.IsNullOrWhiteSpace(review.Note) || review.Note.Trim().Length is < 5 or > 1000)
            return Result.Failure(ErrorCodes.Validation, "Choose a decision and enter a message for the founder (5–1000 characters).");
        var previous = item.StorageKey;
        var approved = item.ApprovedStorageKey;
        var form = BusinessForms.Get(item.DocumentType);
        if (review.Decision == BusinessDecision.Approved)
        {
            var fields = BusinessForms.Read(fieldProtection.Unprotect(id, item.SubmittedDetails));
            var today = DhakaTime.ToDhakaDate(clock.UtcNow);
            if (BusinessForms.Validate(form, fields, today, false) is { } error) return Result.Failure(ErrorCodes.Validation, error);
            if (!review.NameMatches || string.IsNullOrWhiteSpace(review.Source) || review.Source.Trim().Length is < 5 or > 500 ||
                !form.Fields.Select(f => f.Key).ToHashSet(StringComparer.Ordinal).SetEquals(review.Matches))
                return Result.Failure(ErrorCodes.Validation, "Compare every field, confirm the legal entity and record the source checked (5–500 characters).");
            if (item.StorageKey != null && item.OpenedByAccountId != actor.AccountId)
                return Result.Failure(ErrorCodes.Validation, "Open and review the requested document before approving.");
            if (review.Expires < today || review.Expires?.Year > 2100 ||
                fields.TryGetValue("expiry", out var expiry) && review.Expires?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) != expiry)
                return Result.Failure(ErrorCodes.Validation, "Record a current expiry matching the submitted valid-through date.");
            item.Approved = true;
            item.ApprovedAtUtc = clock.UtcNow;
            item.ApprovedLegalName = BusinessChecklist.LegalName(startup.Name);
            item.ApprovedDetails = item.SubmittedDetails;
            item.RegistrySource = review.Source.Trim();
            item.ApprovedStorageKey = item.StorageKey;
            item.ApprovedReferenceUrl = null;
            item.ExpiresAtUtc = review.Expires is { } end ? DhakaTime.FromDhaka(end.AddDays(1).ToDateTime(TimeOnly.MinValue)) : null;
        }
        item.Decision = review.Decision;
        item.AwaitingReview = false;
        item.ReviewedAtUtc = clock.UtcNow;
        item.ReviewerAccountId = actor.AccountId;
        item.ReviewNote = review.Note.Trim();
        await AuditEvidenceAsync(actor, "Business check reviewed", $"evidence:{id}",
            $"{review.Decision}: {item.ReviewNote}" + (review.Decision == BusinessDecision.Approved ? $" · Source: {item.RegistrySource}" : ""), ct);
        await activity.NotifyAccountAsync(item.AccountId, $"Business verification · {BusinessForms.Status(item, clock.UtcNow)}. Open your checklist for details.",
            $"/profile-evidence/business/{id}", ct);
        await QueueReplacedAsync(item, previous, approved, ct);
        return await SaveAsync("Review saved and the founder notified.", ct);
    }
}
