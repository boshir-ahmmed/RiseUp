using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Media;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Media;


/// <summary>
/// Access rules: profile photos/covers and startup logos/covers are public; live post videos are public; teasers and demos are
/// public only when the founder opted in and the startup is verified; pitch videos, decks and pitch documents are visible to the
/// owning founder and to investors who received a pitch from that startup (documents: only those attached to their pitch).
/// </summary>
public sealed class MediaFacade(IMediaRepository media, IFileStorage storage, IMalwareScanner scanner, IPitchRepository pitches,
    ISavedPostRepository postsByMedia, IStartupRepository startups, IInvestorRepository investors, IUnitOfWork uow, IClock clock,
    IProfileRepository profiles, IConversationRepository chats, Conversations.IConversationFacade chatAccess, IPdfPageRenderer pdfPages) : IMediaFacade
{
    public async Task<Result<MediaStream>> OpenAsync(Actor actor, int mediaId, bool download, CancellationToken ct = default)
    {
        var asset = await media.GetByIdAsync(mediaId, ct);
        if (asset is null || asset.DeletedAtUtc is not null) return Guard.NotFound("File");
        var ownerView = await OwnsStartupAsync(actor, asset, ct);
        if (actor.IsInvestor && actor.AccountId is int account && asset.OwnerAccountId == account &&
            asset.Kind is MediaKind.PostImage or MediaKind.PostVideo or MediaKind.VideoPoster)
            ownerView = true;
        // Owners may preview their own quarantined uploads; nobody else sees anything that is not scanned clean.
        if (asset.ScanStatus != ScanStatus.Clean && !(ownerView && asset.ScanStatus == ScanStatus.Pending)) return Guard.NotFound("File");
        var allowDownload = false;
        if (!await CanViewAsync(actor, asset, ownerView, d => allowDownload = d, ct)) return Guard.NotFound("File");
        if (asset.Kind == MediaKind.PitchDeck && !ownerView) return Guard.NotFound("File"); // Readers use watermarked page previews, never the original.
        if (download && !allowDownload && !ownerView) return new Error(ErrorCodes.ForbiddenDocument, "The founder has not enabled download for this file.");
        var stream = await storage.OpenAsync(asset.StorageKey, ct);
        if (stream is null) return Guard.NotFound("File");
        return Result.Success(new MediaStream(stream, asset.ContentType, asset.FileName, download || asset.Kind == MediaKind.ChatAttachment));
    }

    public async Task<Result<PdfPagePreview>> DeckPageAsync(Actor actor, int mediaId, int page, CancellationToken ct = default)
    {
        var asset = await media.GetByIdAsync(mediaId, ct);
        if (asset is not { Kind: MediaKind.PitchDeck, ScanStatus: ScanStatus.Clean, DeletedAtUtc: null, ContentType: "application/pdf" }) return Guard.NotFound("Deck");
        var owner = await OwnsStartupAsync(actor, asset, ct);
        if (!await CanViewAsync(actor, asset, owner, _ => { }, ct)) return Guard.NotFound("Deck");
        await using var source = await storage.OpenAsync(asset.StorageKey, ct);
        if (source is null) return Guard.NotFound("Deck");
        try { return Result.Success(await pdfPages.RenderAsync(source, page, $"{actor.Name} · account {actor.AccountId}", clock.UtcNow, ct)); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new Error(ErrorCodes.InvalidMedia, "This PDF could not be previewed. Ask the founder to upload an unencrypted PDF of up to 20 pages, or try again later.");
        }
    }

    private async Task<bool> CanViewAsync(Actor actor, MediaAsset asset, bool owner, Action<bool> setDownload, CancellationToken ct)
    {
        switch (asset.Kind)
        {
            case MediaKind.ProfilePhoto when asset.OwnerAccountId is int accountId && await startups.GetByOwnerAsync(accountId, ct) is not null:
                var p = await profiles.GetForAccountAsync(accountId, ct);
                return p?.PhotoMediaId == asset.Id && (p.ReviewedPortraitId == asset.Id || actor.AccountId == accountId ||
                    actor.IsAdmin(AdminRole.VerificationAdmin) || actor.IsAdmin(AdminRole.SuperAdmin));
            case MediaKind.StartupLogo or MediaKind.StartupCover:
                return owner || asset.OwnerStartupId is int publicId && await startups.GetByIdAsync(publicId, ct) is
                    { PublicationStatus: PublicationStatus.Published, IsSuspended: false, IsDeleted: false };
            case MediaKind.ProfilePhoto or MediaKind.ProfileLogo or MediaKind.ProfileCover:
                return true;
            case MediaKind.PostImage or MediaKind.PostVideo:
                return owner || await IsPublicPostMediaAsync(asset.Id, ct);
            case MediaKind.ChatAttachment:
                setDownload(true);
                return asset.ScanStatus == ScanStatus.Clean && actor.IsAuthenticated &&
                    await chats.FindAttachmentConversationAsync(asset.Id, ct) is int conversationId &&
                    await chatAccess.CanAccessAsync(actor, conversationId, ct);
            case MediaKind.PitchInfoAttachment:
            {
                if (asset.ScanStatus != ScanStatus.Clean) return false;
                var request = await pitches.FindInfoAttachmentRequestAsync(asset.Id, ct);
                setDownload(true);
                if (request is not { Type: RequestType.Pitch } || asset.OwnerStartupId != request.StartupId) return false;
                return owner || (request.AllowsPitchMediaAt(clock.UtcNow) && actor.InvestorId == request.InvestorId &&
                    await IsCurrentInvestorAsync(actor, ct) && await startups.GetByIdAsync(request.StartupId, ct) is { IsDeleted: false, IsSuspended: false });
            }
            case MediaKind.PitchDocument:
            {
                if (owner) { setDownload(true); return true; }
                var doc = await pitches.FindDocumentByMediaAsync(asset.Id, ct);
                if (doc is null || asset.OwnerStartupId is not int s ||
                    await startups.GetByIdAsync(s, ct) is not { IsDeleted: false, IsSuspended: false }) return false;
                setDownload(doc.AllowDownload);
                return await IsRecipientAsync(actor, s, ct, doc.Id);
            }
        }
        if (asset.Kind == MediaKind.VideoPoster && await postsByMedia.FindPostByMediaAsync(asset.Id, ct) is { } post) return owner || (post.IsLive && await IsVisiblePublisherAsync(post, ct));
        // Pitch package media: pitch/demo/teaser videos, their posters and the deck.
        var package = await pitches.FindPackageByMediaAsync(asset.Id, ct);
        if (package is null) return owner;
        if (owner) return true;
        var startup = await startups.GetByIdAsync(package.StartupId, ct);
        if (startup is null || !startup.IsActiveVerifiedAt(clock.UtcNow)) return false;
        var isTeaser = asset.Id == package.TeaserVideoId || asset.Id == package.TeaserPosterId;
        var isDemo = asset.Id == package.DemoVideoId || asset.Id == package.DemoPosterId;
        if (startup.PublicationStatus == PublicationStatus.Published && ((isTeaser && package.PublicTeaser) || (isDemo && package.PublicDemo))) return true;
        return await IsRecipientAsync(actor, package.StartupId, ct);
    }

    private async Task<bool> IsPublicPostMediaAsync(int id, CancellationToken ct) =>
        await postsByMedia.FindPostByMediaAsync(id, ct) is { IsLive: true } post && await IsVisiblePublisherAsync(post, ct);

    private async Task<bool> IsVisiblePublisherAsync(RiseUp.Entities.Social.StartupPost post, CancellationToken ct) =>
        post.InvestorId is int iid ? (await investors.GetByIdAsync(iid, ct))?.IsActiveVerifiedAt(clock.UtcNow) == true :
        post.StartupId is int sid && await startups.GetByIdAsync(sid, ct) is { IsSuspended: false, IsDeleted: false, PublicationStatus: PublicationStatus.Published };

    private async Task<bool> OwnsStartupAsync(Actor actor, MediaAsset asset, CancellationToken ct) =>
        actor.IsFounder && asset.OwnerStartupId is int id && actor.StartupId == id &&
        await startups.GetByIdAsync(id, ct) is { IsDeleted: false } startup && startup.OwnerAccountId == actor.AccountId;

    private async Task<bool> IsCurrentInvestorAsync(Actor actor, CancellationToken ct) =>
        actor.IsInvestor && await investors.GetByIdAsync(actor.InvestorId!.Value, ct) is { IsDeleted: false, IsSuspended: false } investor &&
        investor.AccountId == actor.AccountId;

    private async Task<bool> IsRecipientAsync(Actor actor, int startupId, CancellationToken ct, int? documentId = null)
    {
        if (!await IsCurrentInvestorAsync(actor, ct)) return false;
        var requests = await pitches.ListPitchesForPairAsync(startupId, actor.InvestorId!.Value, ct);
        return requests.Any(r => r.AllowsPitchMediaAt(clock.UtcNow) &&
            (documentId is null || r.AttachedDocuments.Contains(documentId.Value)));
    }

    public async Task<int> ProcessScanQueueAsync(CancellationToken ct = default)
    {
        var done = 0;
        foreach (var asset in await media.ListPendingScanAsync(25, ct))
        {
            ScanVerdict verdict;
            try
            {
                await using var stream = await storage.OpenAsync(asset.StorageKey, ct);
                verdict = stream is null ? ScanVerdict.Infected : await scanner.ScanAsync(stream, ct);
            }
            catch (IOException ex) when (MediaIntake.BlockedByAntivirus(ex)) { verdict = ScanVerdict.Infected; }
            if (verdict == ScanVerdict.Unavailable) break;   // try again next tick; stays quarantined
            asset.ScanStatus = verdict == ScanVerdict.Clean ? ScanStatus.Clean : ScanStatus.Infected;
            if (asset.ScanStatus == ScanStatus.Infected) { asset.DeletedAtUtc = clock.UtcNow; await storage.DeleteAsync(asset.StorageKey, ct); }
            done++;
        }
        if (done > 0) await uow.SaveChangesAsync(ct);
        return done;
    }
}
