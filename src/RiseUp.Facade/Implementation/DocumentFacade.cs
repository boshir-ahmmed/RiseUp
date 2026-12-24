using Microsoft.Extensions.Logging;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Governance;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.ConfidentialDocuments;

public sealed class DocumentFacade(IDocumentRepository documents, IStartupRepository startups, IInvestorRepository investors, IUnitOfWork uow, IClock clock, ActivityRecorder activity,
    IFileStorage storage, IMalwareScanner scanner, IPdfWatermarker watermarker, ILogger<DocumentFacade> logger) : IDocumentFacade
{
    private async Task<bool> IsOwnerAsync(Actor actor, int startupId, CancellationToken ct) =>
        actor.IsFounder && actor.StartupId == startupId &&
        (await startups.GetManyAsync([startupId], ct)).SingleOrDefault() is { IsDeleted: false } startup && startup.OwnerAccountId == actor.AccountId;

    private async Task<bool> IsVerifiedInvestorAsync(Actor actor, CancellationToken ct) =>
        actor.IsInvestor && actor.InvestorId is int id && (await investors.GetManyAsync([id], ct)).SingleOrDefault() is { } investor &&
        investor.AccountId == actor.AccountId && investor.IsActiveVerifiedAt(clock.UtcNow);

    private async Task<Startup?> OwnedLibraryForUpdateAsync(Actor actor, CancellationToken ct)
    {
        if (!actor.IsFounder || actor.StartupId is not int id) return null;
        var startup = await documents.GetLibraryForUpdateAsync(id, ct);
        return startup is { IsDeleted: false } && startup.OwnerAccountId == actor.AccountId ? startup : null;
    }

    private static bool RequiresNda(PrivateDocument d) => d.Kind is DocumentKind.Financial or DocumentKind.Legal;

    private async Task<bool> CanReceiveAsync(Actor actor, PrivateDocument document, CancellationToken ct) =>
        document.ScanStatus == ScanStatus.Clean && await IsVerifiedInvestorAsync(actor, ct) &&
        await documents.IsSharedAsync(document.Id, actor.InvestorId!.Value, ct);

    public async Task<Result<NdaDocumentDto>> NdaPromptAsync(Actor actor, int documentId, CancellationToken ct)
    {
        var document = await documents.ReadCurrentAsync(documentId, ct);
        if (document is null || !RequiresNda(document) || !await CanReceiveAsync(actor, document, ct) ||
            await documents.HasNdaAsync(document.StartupId, actor.InvestorId!.Value, NdaAgreement.Version, ct))
            return Guard.NotFound("Agreement");
        var startup = await startups.GetByIdAsync(document.StartupId, ct);
        return Result.Success(new NdaDocumentDto(documentId, startup?.Name ?? "Startup", document.FileName));
    }

    public async Task<Result> SetKindAsync(Actor actor, int documentId, DocumentKind kind, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var library = await OwnedLibraryForUpdateAsync(actor, ct);
        var document = await documents.GetByIdAsync(documentId, ct);
        if (library is null || library.IsSuspended || document is null || library.Id != document.StartupId) return Result.Failure(Guard.Forbidden());
        if (document.Kind == DocumentKind.PitchDeck || kind is not (DocumentKind.Supporting or DocumentKind.Financial or DocumentKind.Legal))
            return Result.Failure(ErrorCodes.Validation, "Choose a supporting, financial or legal category for this PDF.");
        if (document.Kind == kind) return Result.Success("Document category unchanged.");
        document.Kind = kind;
        await activity.AuditAsync(actor, "Document category updated", $"document:{documentId}", kind.ToString(), ct: ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Document category saved. Financial and legal files require an NDA and watermarked copies.");
    }

    public async Task<Result> AcceptNdaAsync(Actor actor, int documentId, string version, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var document = await documents.ReadCurrentAsync(documentId, ct);
        if (!actor.IsInvestor || version != NdaAgreement.Version || document is null ||
            document.Kind is not (DocumentKind.Financial or DocumentKind.Legal) ||
            actor.InvestorId is null || !await CanReceiveAsync(actor, document, ct))
            return Result.Failure(Guard.Forbidden());
        if (!await documents.HasNdaAsync(document.StartupId, actor.InvestorId.Value, version, ct))
        {
            await documents.AddNdaAsync(new NdaAcceptance { StartupId = document.StartupId, InvestorId = actor.InvestorId.Value, AgreementVersion = version }, ct);
            await activity.AuditAsync(actor, "NDA accepted", $"startup:{document.StartupId}", version, ct: ct);
            try { await uow.SaveChangesAsync(ct); }
            catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "Refresh and retry the agreement."); }
        }
        await tx.CommitAsync(ct);
        return Result.Success("Agreement accepted for this startup.");
    }

    public async Task<Result<(Stream Content, string FileName)>> OpenAsync(Actor actor, int documentId, CancellationToken ct)
    {
        var permission = await CheckAccessAsync(actor, documentId, ct);
        if (permission.IsFailure) return permission.Error;
        var document = permission.Value!;
        Stream? content;
        try { content = await storage.OpenAsync(document.StorageKey, ct); }
        catch (FileNotFoundException) { return Guard.NotFound("Document"); }
        if (content is null) return Guard.NotFound("Document");
        try
        {
            if (actor.IsInvestor && RequiresNda(document))
            {
                using var source = content;
                try { content = watermarker.Apply(source, $"{actor.Name} (investor {actor.InvestorId})", clock.UtcNow); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                { return new Error(ErrorCodes.Validation, "This PDF could not be watermarked. Ask the founder for an unlocked, readable PDF."); }
            }

            // File I/O and watermarking may outlive a grant. Recheck before releasing bytes.
            await using var tx = await uow.BeginTransactionAsync(ct);
            var current = await CheckAccessAsync(actor, documentId, ct);
            if (current.IsFailure) return current.Error;
            if (current.Value!.Kind != document.Kind || current.Value.StorageKey != document.StorageKey)
                return new Error(ErrorCodes.Conflict, "This document changed. Refresh the library and try again.");
            await activity.AuditAsync(actor, "Confidential document download", $"document:{documentId}", "file prepared", ct: ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            var result = Result.Success((content, document.FileName));
            content = null; // The MVC file result now owns the stream.
            return result;
        }
        finally
        {
            if (content is not null) await content.DisposeAsync();
        }
    }

    public async Task<Result> DeleteAsync(Actor owner, int documentId, CancellationToken ct = default)
    {
        OutboxEvent cleanup;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            var library = await OwnedLibraryForUpdateAsync(owner, ct);
            var document = await documents.GetByIdAsync(documentId, ct);
            if (library is null || document is null || document.StartupId != library.Id)
                return Result.Failure(Guard.Forbidden());

            // The grant FK cascades. Never delete the stored bytes ahead of the database commit.
            documents.Remove(document);
            cleanup = await documents.QueueRemovalAsync(document.StorageKey, ct);
            await activity.AuditAsync(owner, "Library document deleted", $"document:{documentId}", $"startup:{library.Id}", ct: ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await RemoveStoredFileAsync(cleanup, ct);
        return Result.Success("Document removed from the library. All access to this file has ended.");
    }

    private async Task RemoveStoredFileAsync(OutboxEvent entry, CancellationToken ct)
    {
        entry.Attempts++;
        try
        {
            await storage.DeleteAsync(entry.Payload, ct);
            entry.ProcessedAtUtc = clock.UtcNow;
            entry.Payload = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A Windows file handle may still be open. Leave the key for the next scan job.
            logger.LogWarning("Library cleanup {Id} deferred until the next job.", entry.Id);
        }
        await uow.SaveChangesAsync(ct);
    }

    public async Task<int> ProcessScanQueueAsync(CancellationToken ct = default)
    {
        foreach (var pending in await documents.PendingRemovalsAsync(ct))
            await RemoveStoredFileAsync(pending, ct);

        var processed = 0;
        foreach (var d in await documents.ListPendingScanAsync(50, ct))
        {
            ScanVerdict verdict;
            try
            {
                await using var stream = await storage.OpenAsync(d.StorageKey, ct);
                verdict = stream is null ? ScanVerdict.Unavailable : await scanner.ScanAsync(stream, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException ||
                ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                verdict = ScanVerdict.Unavailable;
            }
            var status = verdict switch
            {
                ScanVerdict.Clean => ScanStatus.Clean,
                ScanVerdict.Infected => ScanStatus.Infected,
                _ => ScanStatus.Pending
            };
            if (status == ScanStatus.Pending)
            {
                await documents.SetScanResultAsync(d.Id, status, clock.UtcNow, ct);
                logger.LogWarning("Document {Id} scan deferred.", d.Id);
                continue;
            }
            if (status == ScanStatus.Infected)
            {
                OutboxEvent cleanup;
                await using (var tx = await uow.BeginTransactionAsync(ct))
                {
                    if (!await documents.SetScanResultAsync(d.Id, status, clock.UtcNow, ct)) continue;
                    cleanup = await documents.QueueRemovalAsync(d.StorageKey, ct);
                    await uow.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                }
                await RemoveStoredFileAsync(cleanup, ct);
            }
            else if (!await documents.SetScanResultAsync(d.Id, status, clock.UtcNow, ct)) continue;
            processed++;
        }
        return processed;
    }

    public async Task<IReadOnlyList<DocumentDto>> ListOwnAsync(Actor owner, CancellationToken ct = default)
    {
        if (owner.StartupId is not int id || !await IsOwnerAsync(owner, id, ct)) return [];
        var grants = (await documents.ListActiveGrantsForStartupAsync(id, ct)).ToLookup(g => g.DocumentId, g => g.InvestorId);
        return (await documents.ListForStartupAsync(id, ct))
            .Select(d => new DocumentDto(d.Id, d.FileName, d.Kind, d.SizeBytes, d.ScanStatus, grants[d.Id].ToList())).ToList();
    }

    public async Task<IReadOnlyList<DocumentDto>> ListSharedWithMeAsync(Actor investor, CancellationToken ct = default)
    {
        if (investor.InvestorId is not int id || !await IsVerifiedInvestorAsync(investor, ct)) return [];
        return (await documents.ListSharedAsync(id, ct))
            .Select(d => new DocumentDto(d.Id, d.FileName, d.Kind, d.SizeBytes, d.ScanStatus, [id])).ToList();
    }

    /// <summary>FR-030: one pitch deck (PDF/PPTX ≤ 20 MB) and up to 10 supporting PDFs (≤ 10 MB). Files start quarantined.</summary>
    public async Task<Result<int>> RegisterUploadAsync(Actor owner, string fileName, DocumentKind kind, long sizeBytes, string storageKey, CancellationToken ct = default)
    {
        fileName = Path.GetFileName(fileName?.Replace('\\', '/'))?.Trim() ?? "";
        if (fileName.Length is 0 or > 200 || fileName.Any(char.IsControl) || sizeBytes <= 0 ||
            string.IsNullOrWhiteSpace(storageKey) || storageKey.Length > 200)
            return new Error(ErrorCodes.Validation, "Choose a non-empty file with a name of at most 200 characters.");
        if (!Enum.IsDefined(kind)) return new Error(ErrorCodes.Validation, "Choose a supported document type.");
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        await using var tx = await uow.BeginTransactionAsync(ct);
        var library = await OwnedLibraryForUpdateAsync(owner, ct);
        if (library is null || library.IsSuspended) return Guard.Forbidden();
        var existing = await documents.ListForStartupAsync(library.Id, ct);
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
        var doc = new PrivateDocument { StartupId = library.Id, FileName = fileName, Kind = kind, SizeBytes = sizeBytes, StorageKey = storageKey, ScanStatus = ScanStatus.Pending };
        await documents.AddAsync(doc, ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success(doc.Id, "Uploaded to quarantine. Sharing unlocks once the malware scan is clean.");
    }

    public async Task<Result> GrantAsync(Actor owner, int documentId, int investorId, CancellationToken ct = default)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var startup = await OwnedLibraryForUpdateAsync(owner, ct);
        var d = await documents.ReadCurrentAsync(documentId, ct);
        if (startup is null || d is null || d.StartupId != startup.Id || investorId <= 0) return Result.Failure(Guard.Forbidden());
        if (d.ScanStatus != ScanStatus.Clean) return Result.Failure(ErrorCodes.UploadPendingScan, "This file is still being scanned.");
        if (startup.IsSuspended) return Result.Failure(Guard.Forbidden());
        var investor = (await investors.GetManyAsync([investorId], ct)).SingleOrDefault();
        if (investor is null || !investor.IsActiveVerifiedAt(clock.UtcNow)) return Result.Failure(ErrorCodes.InvestorNotVerified, "Documents can only be shared with verified investors.");
        if (!await documents.CanShareAsync(documentId, investorId, ct))
            return Result.Failure(ErrorCodes.NotConnected, "Sharing requires a connection with no active block.");
        if (await documents.GetActiveGrantAsync(documentId, investorId, ct) is null)
        {
            await documents.AddGrantAsync(new Entities.Startups.DocumentAccessGrant { DocumentId = documentId, InvestorId = investorId, GrantedAtUtc = clock.UtcNow }, ct);
            await activity.AuditAsync(owner, "Document access granted", $"document:{documentId}", $"investor:{investorId}", ct: ct);
            await activity.NotifyAccountAsync(investor.AccountId, $"{startup.Name} shared a confidential document with you.", $"/library#document-{d.Id}", ct);
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Access granted to this investor only.");
    }

    public async Task<Result> RevokeAsync(Actor owner, int documentId, int investorId, CancellationToken ct = default)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var startup = await OwnedLibraryForUpdateAsync(owner, ct);
        var d = await documents.ReadCurrentAsync(documentId, ct);
        if (startup is null || d is null || d.StartupId != startup.Id || investorId <= 0) return Result.Failure(Guard.Forbidden());
        var grant = await documents.GetActiveGrantAsync(documentId, investorId, ct);
        if (grant is null) return Result.Success("Access is already revoked.");
        grant.RevokedAtUtc = clock.UtcNow;
        await activity.AuditAsync(owner, "Document access revoked", $"document:{documentId}", $"investor:{investorId}", ct: ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Access revoked immediately.");
    }

    public async Task<Result<(string StorageKey, string FileName)>> AuthorizeDownloadAsync(Actor actor, int documentId, CancellationToken ct = default)
    {
        var permission = await CheckAccessAsync(actor, documentId, ct);
        if (permission.IsFailure) return permission.Error;
        return Result.Success((permission.Value!.StorageKey, permission.Value.FileName));
    }

    private async Task<Result<PrivateDocument>> CheckAccessAsync(Actor actor, int documentId, CancellationToken ct)
    {
        var d = await documents.ReadCurrentAsync(documentId, ct);
        if (d is null) return Guard.NotFound("Document");
        if (!await IsOwnerAsync(actor, d.StartupId, ct) && !await CanReceiveAsync(actor, d, ct))
            return new Error(ErrorCodes.ForbiddenDocument, "You do not have access to this document.");
        if (d.ScanStatus != ScanStatus.Clean)
            return new Error(ErrorCodes.UploadPendingScan, "Only files with a clean scan can be opened.");
        if (actor.IsInvestor && RequiresNda(d) &&
            !await documents.HasNdaAsync(d.StartupId, actor.InvestorId!.Value, NdaAgreement.Version, ct))
            return new Error("nda_required", "Accept the confidentiality agreement before opening financial or legal files.");
        return Result.Success(d);
    }
}
