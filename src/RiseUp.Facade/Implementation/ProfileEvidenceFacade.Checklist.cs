using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Verification;

public sealed partial class ProfileEvidenceFacade
{
    private async Task AuditEvidenceAsync(Actor actor, string action, string target, string detail, CancellationToken ct)
    {
        // The shared audit schema limits each reason to 500 characters. Retain every part of longer private notes.
        var parts = (detail.Length + 499) / 500;
        for (var offset = 0; offset < detail.Length; offset += 500)
            await activity.AuditAsync(actor, parts > 1 ? $"{action} ({offset / 500 + 1}/{parts})" : action,
                target, detail.Substring(offset, Math.Min(500, detail.Length - offset)), true, ct);
    }

    public async Task<Result<PdfPagePreview>> PreviewAsync(Actor actor, int id, int page, CancellationToken ct)
    {
        var opened = await OpenAsync(actor, id, ct);
        if (opened.IsFailure) return opened.Error;
        await using var stream = opened.Value!;
        var header = new byte[8];
        var length = await stream.ReadAsync(header, ct);
        stream.Position = 0;
        try
        {
            var viewer = $"Private business review · {actor.Name} · admin {actor.AccountId}";
            if (header.AsSpan(0, length).StartsWith("%PDF"u8)) return Result.Success(await pdfPages.RenderAsync(stream, page, viewer, clock.UtcNow, ct));
            if (page != 1) throw new InvalidDataException();
            return Result.Success(await pdfPages.RenderImageAsync(stream, viewer, clock.UtcNow, ct));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            if (await evidence.GetByIdAsync(id, ct) is { } item) { item.OpenedByAccountId = null; await uow.SaveChangesAsync(ct); }
            return new Error(ErrorCodes.InvalidMedia, "Evidence could not be previewed. Request a readable PDF of up to 20 pages, JPEG or PNG, or retry when previews are available.");
        }
    }

    public async Task<Result> RetireRequirementAsync(Actor actor, int id, string reason, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        var item = await evidence.GetByIdAsync(id, ct);
        if (item is not { Required: true, StartupId: not null, DocumentType: BusinessDocumentType.Other or BusinessDocumentType.VatRegistration } || item.AccountId == actor.AccountId)
            return Result.Failure(ErrorCodes.Validation, "Baseline requirements cannot be retired. Only additional or legacy requirements may be changed.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 20 or > 1000)
            return Result.Failure(ErrorCodes.Validation, "Explain why this requirement no longer applies (20–1000 characters).");
        var startup = await startups.GetByIdAsync(item.StartupId.Value, ct);
        if (startup is not { IsDeleted: false, IsSuspended: false } || startup.OwnerAccountId != item.AccountId ||
            startup.LegalStructure != item.LegalStructure) return Result.Failure(Guard.Forbidden());
        item.Required = false;
        item.AwaitingReview = false;
        item.Approved = false;
        item.Decision = BusinessDecision.None;
        startup.BusinessChecklistFingerprint = null;
        await activity.NotifyAccountAsync(item.AccountId, "Your business checklist has changed. Review the updated requirements.", "/profile-evidence", ct);
        await AuditEvidenceAsync(actor, "Additional business requirement retired", $"evidence:{id}", reason.Trim(), ct);
        return await SaveAsync("Requirement retired; evidence retained privately. Confirm the revised checklist before a percentage can be shown.", ct);
    }

    public async Task<Result> EnsureChecklistAsync(Actor actor, int startupId, CancellationToken ct)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended || !(Reviewer(actor) && actor.AccountId != startup.OwnerAccountId ||
            actor.IsFounder && actor.StartupId == startupId && actor.AccountId == startup.OwnerAccountId))
            return Result.Failure(Guard.Forbidden());
        var rows = await evidence.ListAsync(null, startupId, ct);
        var changed = false;
        foreach (var type in BusinessChecklist.Required(startup.LegalStructure))
        {
            if (rows.Any(e => e.LegalStructure == startup.LegalStructure && e.DocumentType == type)) continue;
            await evidence.AddAsync(new ProfileEvidence { AccountId = startup.OwnerAccountId, StartupId = startupId,
                Label = BusinessChecklist.Label(type), DocumentType = type, Required = true,
                LegalStructure = startup.LegalStructure, AwaitingReview = false }, ct);
            changed = true;
        }
        return changed ? await SaveAsync("Baseline checklist prepared. RiseUp must review any additional local or sector requirements.", ct) : Result.Success("Checklist is current.");
    }

    public async Task<Result> ConfirmChecklistAsync(Actor actor, int startupId, string note, string scopeFingerprint, CancellationToken ct)
    {
        if (!Reviewer(actor)) return Result.Failure(Guard.Forbidden());
        await using var tx = await uow.BeginTransactionAsync(ct);
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended || startup.LegalStructure == LegalStructure.Unregistered || startup.OwnerAccountId == actor.AccountId)
            return Result.Failure(Guard.Forbidden());
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length is < 20 or > 1000)
            return Result.Failure(ErrorCodes.Validation, "Record the jurisdiction, VAT, local presence, representation and sector-licence applicability reviewed (20–1000 characters).");
        var prepared = await EnsureChecklistAsync(actor, startupId, ct);
        if (prepared.IsFailure) return prepared;
        var rows = await evidence.ListAsync(null, startupId, ct);
        var current = BusinessChecklist.Fingerprint(startup, rows);
        if (scopeFingerprint != current)
        {
            // Keep any missing baseline rows prepared for a legacy company, without confirming them.
            await tx.CommitAsync(ct);
            return Result.Failure(ErrorCodes.Conflict, "The checklist changed. Review the updated requirements before confirming.");
        }
        startup.BusinessChecklistFingerprint = current;
        startup.BusinessChecklistConfirmedAtUtc = clock.UtcNow;
        startup.BusinessChecklistConfirmedByAccountId = actor.AccountId;
        await activity.NotifyAccountAsync(startup.OwnerAccountId, "RiseUp confirmed the scope of your business checklist.", "/profile-evidence", ct);
        await AuditEvidenceAsync(actor, "Business checklist confirmed", $"startup:{startupId}", note.Trim(), ct);
        var result = await SaveAsync("Checklist scope confirmed. Only approved, current required documents count.", ct);
        if (result.IsSuccess) await tx.CommitAsync(ct);
        return result;
    }

    public async Task InvalidateBusinessIdentityAsync(int startupId, CancellationToken ct)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null) return;
        startup.BusinessChecklistFingerprint = null;
        foreach (var row in await evidence.ListAsync(null, startupId, ct))
        {
            row.Approved = false;
            row.OpenedByAccountId = null;
            row.AwaitingReview = row.SubmittedDetails is null && (row.StorageKey is not null || row.ReferenceUrl is not null);
            if (row.SubmittedDetails is not null)
            {
                row.Decision = BusinessDecision.Changes;
                row.ReviewNote = "Your business profile changed. Confirm the current details and resubmit.";
            }
        }
        // Saved with the profile edit. Previous approved files and audit records are retained.
    }

    public async Task<IReadOnlyDictionary<int, string>> StartupNamesAsync(Actor actor, CancellationToken ct)
    {
        var rows = await ListAsync(actor, ct);
        var ids = rows.Where(e => e.StartupId.HasValue).Select(e => e.StartupId!.Value).Distinct().ToList();
        return (await startups.GetManyAsync(ids, ct)).ToDictionary(s => s.Id, s => s.Name);
    }

    public async Task<BusinessVerification?> BusinessStatusAsync(int startupId, CancellationToken ct)
    {
        var startup = await startups.GetByIdAsync(startupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended || startup.LegalStructure == LegalStructure.Unregistered) return null;
        var rows = (await evidence.ListAsync(null, startupId, ct)).Where(e => e.LegalStructure == startup.LegalStructure).ToList();
        var baseline = BusinessChecklist.Required(startup.LegalStructure);
        var required = rows.Where(e => e.Required || baseline.Contains(e.DocumentType)).ToList();
        var missing = baseline.Where(type => required.All(e => e.DocumentType != type)).ToList();
        var counted = required.Where(e => BusinessChecklist.Counts(e, startup, clock.UtcNow)).ToList();
        var confirmed = missing.Count == 0 && startup.BusinessChecklistFingerprint == BusinessChecklist.Fingerprint(startup, rows);
        var checks = required.Select(e => new BusinessDocumentCheck(e.DocumentType == BusinessDocumentType.Other ? e.Label : BusinessChecklist.Label(e.DocumentType),
            BusinessChecklist.Counts(e, startup, clock.UtcNow) ? e.ExpiresAtUtc <= clock.UtcNow ? "Renewal due" : "Approved" :
            e.Approved && e.ExpiresAtUtc <= clock.UtcNow ? "Expired" : "Unverified",
            BusinessChecklist.Counts(e, startup, clock.UtcNow) ? e.ApprovedAtUtc : null,
            BusinessChecklist.Counts(e, startup, clock.UtcNow) ? e.ExpiresAtUtc : null)).ToList();
        checks.AddRange(missing.Select(type => new BusinessDocumentCheck(BusinessChecklist.Label(type), "Unverified", null, null)));
        // A licence or partnership deed is a distinct check, not a company registration certificate.
        var proof = startup.LegalStructure switch
        {
            LegalStructure.SoleProprietorship => BusinessDocumentType.TradeLicence,
            LegalStructure.Partnership => BusinessDocumentType.PartnershipDeed,
            LegalStructure.ForeignEntity => BusinessDocumentType.ForeignIncorporation,
            _ => BusinessDocumentType.Incorporation
        };
        var currentProof = confirmed && counted.Any(e => e.DocumentType == proof &&
            (e.ExpiresAtUtc is null || e.ExpiresAtUtc > clock.UtcNow));
        return new(required.Count + missing.Count, counted.Count, counted.Count(e => e.ExpiresAtUtc <= clock.UtcNow),
            confirmed, checks, startup.IsActiveVerifiedAt(clock.UtcNow), currentProof ? proof : null);
    }
}
