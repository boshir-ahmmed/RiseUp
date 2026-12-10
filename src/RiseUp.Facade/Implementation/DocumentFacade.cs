using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Startups;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.ConfidentialDocuments;

public sealed class DocumentFacade(IDocumentRepository documents, IStartupRepository startups, IInvestorRepository investors, IUnitOfWork uow, IClock clock, ActivityRecorder activity,
    IFileStorage storage, IMalwareScanner scanner, IPdfWatermarker watermarker) : IDocumentFacade
{
    public async Task<Result<NdaDocumentDto>> NdaPromptAsync(Actor actor, int documentId, CancellationToken ct)
    {
        var permission = await AuthorizeDownloadAsync(actor, documentId, ct);
        if (permission.IsSuccess || permission.Error.Code != "nda_required") return Guard.NotFound("Agreement");
        var document = (await documents.GetByIdAsync(documentId, ct))!;
        var startup = await startups.GetByIdAsync(document.StartupId, ct);
        return Result.Success(new NdaDocumentDto(documentId, startup?.Name ?? "Startup", document.FileName));
    }

    public async Task<Result> SetKindAsync(Actor actor, int documentId, DocumentKind kind, CancellationToken ct)
    {
        var document = await documents.GetByIdAsync(documentId, ct);
        if (!actor.IsFounder || document is null || document.StartupId != actor.StartupId) return Result.Failure(Guard.Forbidden());
        if (document.Kind == DocumentKind.PitchDeck || kind is not (DocumentKind.Supporting or DocumentKind.Financial or DocumentKind.Legal))
            return Result.Failure(ErrorCodes.Validation, "Choose a supporting, financial or legal category for this PDF.");
        document.Kind = kind;
        await activity.AuditAsync(actor, "Document category updated", $"document:{documentId}", kind.ToString(), ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success("Document category saved. Financial and legal files require an NDA and watermarked copies.");
    }

    public async Task<Result> AcceptNdaAsync(Actor actor, int documentId, string version, CancellationToken ct)
    {
        var document = await documents.GetByIdAsync(documentId, ct);
        if (!actor.IsInvestor || version != NdaAgreement.Version || document is null ||
            document.Kind is not (DocumentKind.Financial or DocumentKind.Legal) ||
            await documents.GetActiveGrantAsync(documentId, actor.InvestorId!.Value, ct) is null ||
            (await investors.GetByIdAsync(actor.InvestorId.Value, ct))?.IsActiveVerifiedAt(clock.UtcNow) != true)
            return Result.Failure(Guard.Forbidden());
        if (!await documents.HasNdaAsync(document.StartupId, actor.InvestorId.Value, version, ct))
        {
            await documents.AddNdaAsync(new NdaAcceptance { StartupId = document.StartupId, InvestorId = actor.InvestorId.Value, AgreementVersion = version }, ct);
            await activity.AuditAsync(actor, "NDA accepted", $"startup:{document.StartupId}", version, ct: ct);
            try { await uow.SaveChangesAsync(ct); }
            catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "Refresh and retry the agreement."); }
        }
        return Result.Success("Agreement accepted for this startup.");
    }

    public async Task<Result<(Stream Content, string FileName)>> OpenAsync(Actor actor, int documentId, CancellationToken ct)
    {
        var permission = await AuthorizeDownloadAsync(actor, documentId, ct);
        if (permission.IsFailure) return permission.Error;
        var document = await documents.GetByIdAsync(documentId, ct);
        var stream = await storage.OpenAsync(permission.Value.StorageKey, ct);
        if (stream is null) return Guard.NotFound("Document");
        if (actor.IsInvestor && document!.Kind is DocumentKind.Financial or DocumentKind.Legal)
        {
            using (stream)
            {
                try { return Result.Success((watermarker.Apply(stream, $"{actor.Name} (investor {actor.InvestorId})", clock.UtcNow), document.FileName)); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { return new Error(ErrorCodes.Validation, "This PDF could not be watermarked. Ask the founder for an unlocked, readable PDF."); }
            }
        }
        return Result.Success((stream, permission.Value.FileName));
    }

    public async Task<int> ProcessScanQueueAsync(CancellationToken ct = default)
    {
        var processed = 0;
        foreach (var d in await documents.ListPendingScanAsync(50, ct))
        {
            await using var stream = await storage.OpenAsync(d.StorageKey, ct);
            if (stream is null) continue;
            var verdict = await scanner.ScanAsync(stream, ct);
            if (verdict == ScanVerdict.Unavailable) continue;   // stay quarantined
            d.ScanStatus = verdict == ScanVerdict.Clean ? ScanStatus.Clean : ScanStatus.Infected;
            if (verdict == ScanVerdict.Infected) await storage.DeleteAsync(d.StorageKey, ct);
            processed++;
        }
        if (processed > 0) await uow.SaveChangesAsync(ct);
        return processed;
    }

    public async Task<IReadOnlyList<DocumentDto>> ListOwnAsync(Actor owner, CancellationToken ct = default)
    {
        if (!owner.IsFounder || owner.StartupId is null) return [];
        var result = new List<DocumentDto>();
        foreach (var d in await documents.ListForStartupAsync(owner.StartupId.Value, ct))
        {
            var grants = new List<int>();
            foreach (var i in await investors.ListActiveVerifiedAsync(500, ct))
                if (await documents.GetActiveGrantAsync(d.Id, i.Id, ct) is not null) grants.Add(i.Id);
            result.Add(new DocumentDto(d.Id, d.FileName, d.Kind, d.SizeBytes, d.ScanStatus, grants));
        }
        return result;
    }

    public async Task<IReadOnlyList<DocumentDto>> ListSharedWithMeAsync(Actor investor, CancellationToken ct = default)
    {
        if (!investor.IsInvestor) return [];
        var result = new List<DocumentDto>();
        foreach (var g in await documents.ListActiveGrantsForInvestorAsync(investor.InvestorId!.Value, ct))
            if (await documents.GetByIdAsync(g.DocumentId, ct) is { ScanStatus: ScanStatus.Clean } d)
                result.Add(new DocumentDto(d.Id, d.FileName, d.Kind, d.SizeBytes, d.ScanStatus, [investor.InvestorId.Value]));
        return result;
    }

    /// <summary>FR-030: one pitch deck (PDF/PPTX ≤ 20 MB) and up to 10 supporting PDFs (≤ 10 MB). Files start quarantined.</summary>
    public async Task<Result<int>> RegisterUploadAsync(Actor owner, string fileName, DocumentKind kind, long sizeBytes, string storageKey, CancellationToken ct = default)
    {
        if (!owner.IsFounder || owner.StartupId is null) return Guard.Forbidden();
        if (!Enum.IsDefined(kind)) return new Error(ErrorCodes.Validation, "Choose a supported document type.");
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var existing = await documents.ListForStartupAsync(owner.StartupId.Value, ct);
        if (kind == DocumentKind.PitchDeck)
        {
            if (ext is not (".pdf" or ".pptx")) return new Error(ErrorCodes.Validation, "Pitch decks must be PDF or PPTX.");
            if (sizeBytes > BusinessRules.PitchDeckMaxBytes) return new Error(ErrorCodes.Validation, "Pitch decks are limited to 20 MB.");
            if (existing.Any(d => d.Kind == DocumentKind.PitchDeck)) return new Error(ErrorCodes.Conflict, "Only one pitch deck is allowed. Delete the current deck first.");
        }
        else
        {
            if (ext != ".pdf") return new Error(ErrorCodes.Validation, "Supporting documents must be PDF.");
            if (sizeBytes > BusinessRules.SupportingDocMaxBytes) return new Error(ErrorCodes.Validation, "Supporting documents are limited to 10 MB.");
            if (existing.Count(d => d.Kind != DocumentKind.PitchDeck) >= BusinessRules.SupportingDocMaxCount) return new Error(ErrorCodes.Conflict, "Maximum of 10 supporting documents reached.");
        }
        var doc = new PrivateDocument { StartupId = owner.StartupId.Value, FileName = Path.GetFileName(fileName), Kind = kind, SizeBytes = sizeBytes, StorageKey = storageKey, ScanStatus = ScanStatus.Pending };
        await documents.AddAsync(doc, ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success(doc.Id, "Uploaded to quarantine. Sharing unlocks once the malware scan is clean.");
    }

    public async Task<Result> GrantAsync(Actor owner, int documentId, int investorId, CancellationToken ct = default)
    {
        var d = await documents.GetByIdAsync(documentId, ct);
        if (d is null || !owner.IsFounder || owner.StartupId != d.StartupId) return Result.Failure(Guard.Forbidden());
        if (d.ScanStatus != ScanStatus.Clean) return Result.Failure(ErrorCodes.UploadPendingScan, "This file is still being scanned.");
        var investor = await investors.GetByIdAsync(investorId, ct);
        if (investor is null || !investor.IsActiveVerifiedAt(clock.UtcNow)) return Result.Failure(ErrorCodes.InvestorNotVerified, "Documents can only be shared with verified investors.");
        if (await documents.GetActiveGrantAsync(documentId, investorId, ct) is null)
        {
            await documents.AddGrantAsync(new Entities.Startups.DocumentAccessGrant { DocumentId = documentId, InvestorId = investorId, GrantedAtUtc = clock.UtcNow }, ct);
            var startup = await startups.GetByIdAsync(d.StartupId, ct);
            await activity.NotifyAccountAsync(investor.AccountId, $"{startup?.Name ?? "A startup"} shared {d.FileName} with you.", $"/library#document-{d.Id}", ct);
        }
        await uow.SaveChangesAsync(ct);
        return Result.Success("Access granted to this investor only.");
    }

    public async Task<Result> RevokeAsync(Actor owner, int documentId, int investorId, CancellationToken ct = default)
    {
        var d = await documents.GetByIdAsync(documentId, ct);
        if (d is null || !owner.IsFounder || owner.StartupId != d.StartupId) return Result.Failure(Guard.Forbidden());
        if (await documents.GetActiveGrantAsync(documentId, investorId, ct) is { } grant) grant.RevokedAtUtc = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        return Result.Success("Access revoked immediately.");
    }

    public async Task<Result<(string StorageKey, string FileName)>> AuthorizeDownloadAsync(Actor actor, int documentId, CancellationToken ct = default)
    {
        var d = await documents.GetByIdAsync(documentId, ct);
        if (d is null) return Guard.NotFound("Document");
        if (d.ScanStatus != ScanStatus.Clean) return new Error(ErrorCodes.UploadPendingScan, "This file is still being scanned.");
        var allowed = (actor.IsFounder && actor.StartupId == d.StartupId) ||
                      (actor.IsInvestor && await documents.GetActiveGrantAsync(d.Id, actor.InvestorId!.Value, ct) is not null &&
                       (await investors.GetByIdAsync(actor.InvestorId!.Value, ct))?.IsActiveVerifiedAt(clock.UtcNow) == true);
        if (!allowed) return new Error(ErrorCodes.ForbiddenDocument, "You do not have access to this document.");
        if (actor.IsInvestor && d.Kind is DocumentKind.Financial or DocumentKind.Legal &&
            !await documents.HasNdaAsync(d.StartupId, actor.InvestorId!.Value, NdaAgreement.Version, ct))
            return new Error("nda_required", "Accept the confidentiality agreement before opening financial or legal files.");
        await activity.AuditAsync(actor, "Confidential document download", $"document:{d.Id}", "authorised access", ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success((d.StorageKey, d.FileName));
    }
}
