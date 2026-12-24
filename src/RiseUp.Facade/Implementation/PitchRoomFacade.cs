using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Pitching;
using RiseUp.Facade.Common;
using RiseUp.Facade.Media;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Pitching;


/// <summary>
/// Pitch room: only the receiving investor and the owning founder can open it. Engagement is recorded for the receiving investor
/// only. Q&amp;A (max 5 questions while pending) is private and never read by AI. "Request more information" never pauses the
/// 14-day decision window. Accept/decline go through <c>IConnectionRequestFacade.RespondAsync</c> (one connection, one chat).
/// </summary>
public sealed class PitchRoomFacade(IConnectionRepository requests, IPitchRepository pitches, IStartupRepository startups, IInvestorRepository investors,
    IShortlistRepository shortlist, MediaIntake mediaIntake, PitchPackageFacade packages, NameDirectory names, IUnitOfWork uow, IClock clock, ActivityRecorder activity, RiseUp.Facade.Verification.IProfileEvidenceFacade businessEvidence) : IPitchRoomFacade
{
    private enum Role { None, Investor, Founder }

    private async Task<(ConnectionRequest? Request, Role Role)> LoadAsync(Actor actor, int requestId, CancellationToken ct)
    {
        var r = await requests.GetByIdAsync(requestId, ct);
        if (r is null || r.Type != RequestType.Pitch) return (null, Role.None);
        if (actor.IsInvestor && actor.InvestorId == r.InvestorId &&
            await investors.GetByIdAsync(r.InvestorId, ct) is { IsDeleted: false, IsSuspended: false } investor &&
            investor.AccountId == actor.AccountId) return (r, Role.Investor);
        if (actor.IsFounder && actor.StartupId == r.StartupId &&
            await startups.GetByIdAsync(r.StartupId, ct) is { IsDeleted: false } startup &&
            startup.OwnerAccountId == actor.AccountId) return (r, Role.Founder);
        return (r, Role.None);
    }

    private bool IsOpen(ConnectionRequest request) =>
        request.StatusAt(clock.UtcNow) == RequestStatus.Pending;

    private static RoomStatsDto Stats(PitchEngagement? e) => new(e?.OpenedAtUtc, e?.PitchWatchPercent ?? 0, e?.DemoWatchPercent ?? 0, e?.SlidesViewed ?? 0, e?.DocumentsViewedCount ?? 0);

    public async Task<Result<PitchRoomDto>> GetAsync(Actor actor, int requestId, CancellationToken ct = default)
    {
        ConnectionRequest? r = null; var role = Role.None;
        if (requestId == 0)
        {
            if (!actor.IsFounder || actor.StartupId is null) return Guard.Forbidden("Only founders can preview their pitch room.");
            role = Role.Founder;
        }
        else
        {
            (r, role) = await LoadAsync(actor, requestId, ct);
            if (r is null) return Guard.NotFound("Pitch");
            if (role == Role.None) return Guard.Forbidden("Only the receiving investor and the founder can open this pitch room.");
        }
        var startupId = r?.StartupId ?? actor.StartupId!.Value;
        var s = await startups.GetByIdAsync(startupId, ct);
        if (s is null || s.IsDeleted) return Guard.NotFound("Startup");
        if (role == Role.Founder && s.OwnerAccountId != actor.AccountId) return Guard.Forbidden();
        var now = clock.UtcNow;
        var canViewFiles = role == Role.Founder || (!s.IsSuspended && r?.AllowsPitchMediaAt(now) == true);
        var package = canViewFiles ? await pitches.GetPackageAsync(startupId, ct) : null;
        if (package is null && requestId == 0) package = new PitchPackage { StartupId = startupId };
        PitchEngagement? engagement = null;
        if (r is not null)
        {
            if (r.Status == RequestStatus.Pending && now >= r.ExpiresAtUtc) { r.Status = RequestStatus.Expired; r.DecidedAtUtc = r.ExpiresAtUtc; }
            engagement = await pitches.GetEngagementAsync(r.Id, ct);
            if (role == Role.Investor && canViewFiles && engagement?.OpenedAtUtc is null)
            {
                if (engagement is null) { engagement = new PitchEngagement { RequestId = r.Id }; await pitches.AddEngagementAsync(engagement, ct); }
                engagement.OpenedAtUtc = now;
                var investorName = (await investors.GetByIdAsync(r.InvestorId, ct))?.DisplayName;
                await activity.NotifyAccountAsync(s.OwnerAccountId, $"{investorName} opened your pitch room.", $"/pitch-room/{r.Id}", ct);
            }
            try { await uow.SaveChangesAsync(ct); } catch (PersistenceConflictException) { /* concurrent first-open: harmless */ }
        }
        var attached = r is null ? null : r.AttachedDocuments.ToHashSet();
        var dto = package is null ? null : await packages.ToDtoAsync(package, s, attached, ct);
        // Investors never see quarantined media.
        if (role == Role.Investor && dto is not null) dto = dto with
        {
            Pitch = dto.Pitch is { Scan: ScanStatus.Clean } ? dto.Pitch : null, Demo = dto.Demo is { Scan: ScanStatus.Clean } ? dto.Demo : null,
            Teaser = dto.Teaser is { Scan: ScanStatus.Clean } ? dto.Teaser : null, DeckFile = dto.DeckFile is { Scan: ScanStatus.Clean } ? dto.DeckFile : null,
            Documents = dto.Documents.Where(d => d.Scan == ScanStatus.Clean).ToList(),
        };
        var questions = r is null ? [] : (await pitches.ListQuestionsAsync(r.Id, ct)).Select(q => new RoomQuestionDto(q.Id, q.AskerName, q.Text, q.CreatedAtUtc, q.Answer, q.AnsweredAtUtc)).ToList();
        var infoItems = r is null ? [] : (await pitches.ListInfoItemsAsync(r.Id, ct)).Select(item =>
        {
            var file = canViewFiles && item.ReplyMedia is { ScanStatus: ScanStatus.Clean, DeletedAtUtc: null } ? item.ReplyMedia : null;
            return new PitchInfoItemDto(item.Id, item.CreatedAtUtc, item.Prompt, item.ReplyText, item.AnsweredAtUtc, file?.FileName,
                file is null ? null : UrlRewrite.Media(file.Id) + "?download=true");
        }).ToList();
        var pending = r is not null && IsOpen(r) && !s.IsSuspended;
        var investor = r is null ? null : await investors.GetByIdAsync(r.InvestorId, ct);
        var conn = r is null ? null : await requests.GetConnectionAsync(r.StartupId, r.InvestorId, ct);
        var shortlisted = role == Role.Investor && await shortlist.GetAsync(r!.InvestorId, r.StartupId, ct) is not null;
        return Result.Success(new PitchRoomDto(r?.Id, r is null, role == Role.Investor, role == Role.Founder, s.Id, s.Name, s.Tagline, s.Industry, s.Stage, s.Location, s.ColorIndex,
            s.LogoMediaId is null ? null : UrlRewrite.Media(s.LogoMediaId), s.IsActiveVerifiedAt(clock.UtcNow), s.IsSuspended, investor?.DisplayName, r?.SentAtUtc, r?.ExpiresAtUtc, r?.Status,
            r?.PackageVersion, r?.Message, r?.InfoRequestedAtUtc, r?.InfoRequestMessage, dto, questions,
            role == Role.Investor && pending && questions.Count < BusinessRules.PitchQuestionsMax, Math.Max(0, BusinessRules.PitchQuestionsMax - questions.Count),
            role == Role.Investor && pending, role == Role.Founder && pending, role == Role.Founder && r is not null ? Stats(engagement) : null,
            shortlisted, conn?.ConversationId, infoItems, r?.DecisionNote, await businessEvidence.BusinessStatusAsync(s.Id, ct)));
    }

    public async Task<Result> TrackAsync(Actor actor, int requestId, TrackInput input, CancellationToken ct = default)
    {
        var (r, role) = await LoadAsync(actor, requestId, ct);
        if (r is null || role != Role.Investor) return Result.Success();   // founders/previews are never tracked
        if (!r.AllowsPitchMediaAt(clock.UtcNow)) return Result.Success();
        var e = await pitches.GetEngagementAsync(r.Id, ct);
        if (e is null) { e = new PitchEngagement { RequestId = r.Id, OpenedAtUtc = clock.UtcNow }; await pitches.AddEngagementAsync(e, ct); }
        switch (input.Kind)
        {
            case "video" when input.Percent is int pct:
                pct = Math.Clamp(pct, 0, 100);
                if (input.Slot == PitchVideoSlot.Demo) e.DemoWatchPercent = Math.Max(e.DemoWatchPercent, pct); else e.PitchWatchPercent = Math.Max(e.PitchWatchPercent, pct);
                break;
            case "slide" when input.Slide is int i && i >= 0 && i < BusinessRules.DeckSlidesMax:
                e.SlidesViewedMask |= 1L << i;
                break;
            case "doc" when input.DocumentId is int d && r.AttachedDocuments.Contains(d):
                var seen = e.DocumentsViewed.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                if (seen.Add(d.ToString())) e.DocumentsViewed = string.Join(',', seen);
                break;
            default: return Result.Failure(ErrorCodes.Validation, "Unknown tracking event.");
        }
        try { await uow.SaveChangesAsync(ct); } catch (PersistenceConflictException) { /* concurrent progress update: the next tick wins */ }
        return Result.Success();
    }

    public async Task<Result> AskAsync(Actor actor, int requestId, string text, CancellationToken ct = default)
    {
        var (r, role) = await LoadAsync(actor, requestId, ct);
        if (r is null || role != Role.Investor) return Result.Failure(Guard.Forbidden("Only the receiving investor can ask questions."));
        if (!IsOpen(r)) return Result.Failure(ErrorCodes.NotPending, "Questions are open only while the pitch is pending.");
        text = (text ?? "").Trim();
        if (text.Length is 0 or > BusinessRules.PitchQuestionMax) return Result.Failure(ErrorCodes.Validation, $"Questions must be 1–{BusinessRules.PitchQuestionMax} characters.");
        if ((await pitches.ListQuestionsAsync(r.Id, ct)).Count >= BusinessRules.PitchQuestionsMax)
            return Result.Failure(ErrorCodes.LimitReached, $"You can ask up to {BusinessRules.PitchQuestionsMax} questions per pitch.");
        var s = await startups.GetByIdAsync(r.StartupId, ct);
        if (s is not { IsDeleted: false, IsSuspended: false }) return Result.Failure(Guard.Forbidden());
        var name = await names.CurrentNameAsync(actor, ct);
        // Deliberately NOT sent to the content-safety model: Q&A is private, report-moderated like chat (FR-107).
        await pitches.AddQuestionAsync(new PitchQuestion { RequestId = r.Id, AskedByAccountId = actor.AccountId!.Value, AskerName = name, Text = text }, ct);
        await activity.NotifyAccountAsync(s.OwnerAccountId, $"{name} asked a question in your pitch room.", $"/pitch-room/{r.Id}#qa", ct);
        return await SaveDiscussionAsync(r, "Question sent to the founder.", ct);
    }

    public async Task<Result> AnswerAsync(Actor actor, int questionId, string text, CancellationToken ct = default)
    {
        // Keep the first read of the answer and the parent request in the same transaction.
        await using var tx = await uow.BeginTransactionAsync(ct);
        var q = await pitches.GetQuestionAsync(questionId, ct);
        if (q is null) return Result.Failure(Guard.NotFound("Question"));
        var (r, role) = await LoadAsync(actor, q.RequestId, ct);
        if (r is null || role != Role.Founder) return Result.Failure(Guard.Forbidden("Only the Main Startup Owner can answer pitch questions."));
        if (!IsOpen(r)) return Result.Failure(ErrorCodes.NotPending, "This pitch is no longer pending.");
        if (q.Answer is not null) return Result.Failure(ErrorCodes.Conflict, "This question was already answered.");
        text = (text ?? "").Trim();
        if (text.Length is 0 or > BusinessRules.PitchAnswerMax) return Result.Failure(ErrorCodes.Validation, $"Answers must be 1–{BusinessRules.PitchAnswerMax} characters.");
        var investor = await investors.GetByIdAsync(r.InvestorId, ct);
        var s = await startups.GetByIdAsync(r.StartupId, ct);
        if (s is not { IsDeleted: false, IsSuspended: false } || investor is not { IsDeleted: false, IsSuspended: false })
            return Result.Failure(Guard.Forbidden());
        q.Answer = text; q.AnsweredAtUtc = clock.UtcNow;
        await activity.NotifyAccountAsync(investor.AccountId, $"{s.Name} answered your question.", $"/pitch-room/{r.Id}#question-{q.Id}", ct);
        var result = await SaveDiscussionAsync(r, "Answer posted.", ct);
        if (result.IsSuccess) await tx.CommitAsync(ct);
        return result;
    }

    public async Task<Result> RequestMoreInfoAsync(Actor actor, int requestId, string message, CancellationToken ct = default)
    {
        var (r, role) = await LoadAsync(actor, requestId, ct);
        if (r is null || role != Role.Investor) return Result.Failure(Guard.Forbidden());
        if (!IsOpen(r)) return Result.Failure(ErrorCodes.NotPending, "This pitch is no longer pending.");
        var prompts = (message ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (prompts.Length is 0 or > BusinessRules.MoreInfoBatchMax || prompts.Any(p => p.Length > BusinessRules.MoreInfoMax))
            return Result.Failure(ErrorCodes.Validation, $"Enter up to {BusinessRules.MoreInfoBatchMax} items, one per line, with up to {BusinessRules.MoreInfoMax} characters each.");

        var startup = await startups.GetByIdAsync(r.StartupId, ct);
        if (startup is null || startup.IsSuspended || startup.IsDeleted) return Result.Failure(Guard.Forbidden());
        await pitches.AddInfoItemsAsync(prompts.Select(prompt => new PitchInfoItem { RequestId = r.Id, Prompt = prompt }), ct);
        r.InfoRequestedAtUtc = clock.UtcNow;
        r.InfoRequestMessage = prompts[^1];
        var name = await names.CurrentNameAsync(actor, ct);
        await activity.NotifyAccountAsync(startup.OwnerAccountId, $"{name} requested more information on your pitch.", $"/pitch-room/{r.Id}#information", ct);
        return await SaveDiscussionAsync(r, "Request sent to the founder.", ct);
    }

    public async Task<Result> ReplyToInfoAsync(Actor actor, int requestId, int itemId, string? text, UploadedFile? file, CancellationToken ct = default)
    {
        var (r, role) = await LoadAsync(actor, requestId, ct);
        if (r is null || role != Role.Founder) return Result.Failure(Guard.Forbidden("Only the founder of this pitch can reply."));
        if (!IsOpen(r))
            return Result.Failure(ErrorCodes.NotPending, "This pitch is no longer pending.");
        var startup = await startups.GetByIdAsync(r.StartupId, ct);
        if (startup is null || startup.IsDeleted || startup.IsSuspended) return Result.Failure(Guard.Forbidden());
        var item = await pitches.GetInfoItemAsync(requestId, itemId, ct);
        if (item is null) return Result.Failure(Guard.NotFound("Requested item"));
        if (item.AnsweredAtUtc.HasValue) return Result.Failure(ErrorCodes.Conflict, "This item already has a reply.");
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) && file is null) return Result.Failure(ErrorCodes.Validation, "Write a reply or attach a file.");
        if (text?.Length > BusinessRules.MoreInfoReplyMax)
            return Result.Failure(ErrorCodes.Validation, $"Replies can contain up to {BusinessRules.MoreInfoReplyMax} characters.");

        if (file is not null)
        {
            var accepted = await mediaIntake.AcceptAsync(MediaKind.PitchInfoAttachment, file, startup.Id, actor.AccountId, null, ct);
            if (accepted.IsFailure) return Result.Failure(accepted.Error);
            item.ReplyMedia = accepted.Value;
        }
        item.ReplyText = string.IsNullOrEmpty(text) ? null : text;
        item.AnsweredAtUtc = clock.UtcNow;
        var investor = await investors.GetByIdAsync(r.InvestorId, ct);
        await activity.NotifyAccountAsync(investor?.AccountId, $"{startup.Name} replied to your information request.", $"/pitch-room/{r.Id}#info-{item.Id}", ct);
        return await SaveDiscussionAsync(r, "Reply sent to the investor.", ct);
    }

    private async Task<Result> SaveDiscussionAsync(ConnectionRequest request, string message, CancellationToken ct)
    {
        // Include the parent in the same optimistic write as the items, attachment and notification.
        if (clock.UtcNow >= request.ExpiresAtUtc) return Result.Failure(ErrorCodes.NotPending, "This pitch has expired.");
        request.Version = Guid.NewGuid();
        try { await uow.SaveChangesAsync(ct); }
        catch (PersistenceConflictException) { return Result.Failure(ErrorCodes.Conflict, "The pitch changed. Check the latest details before trying again."); }
        return Result.Success(message);
    }

    public async Task<IReadOnlyList<SentPitchDto>> ListSentAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.IsFounder || actor.StartupId is not int sid ||
            await startups.GetByIdAsync(sid, ct) is not { IsDeleted: false } startup || startup.OwnerAccountId != actor.AccountId) return [];
        var list = (await requests.ListForStartupAsync(actor.StartupId.Value, ct)).Where(r => r.Type == RequestType.Pitch).ToList();
        var ids = list.Select(r => r.Id).ToList();
        var engagement = await pitches.ListEngagementsAsync(ids, ct);
        var questions = await pitches.CountQuestionsAsync(ids, ct);
        var names = (await investors.GetManyAsync(list.Select(r => r.InvestorId).Distinct().ToList(), ct)).ToDictionary(i => i.Id, i => i.DisplayName);
        var now = clock.UtcNow;
        return list.Select(r => new SentPitchDto(r.Id, r.InvestorId, names.GetValueOrDefault(r.InvestorId, "Investor"), r.SentAtUtc, r.ExpiresAtUtc, r.StatusAt(now), r.PackageVersion,
            r.AttachedDocuments.Count(), Stats(engagement.GetValueOrDefault(r.Id)), questions.GetValueOrDefault(r.Id).Total, questions.GetValueOrDefault(r.Id).Unanswered,
            r.InfoRequestedAtUtc is not null)).ToList();
    }
}
