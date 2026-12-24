using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Governance;
using RiseUp.Facade.Common;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Moderation;

public sealed class ModerationFacade(IGovernanceRepository governance, IStartupRepository startups, IConversationRepository conversations, Conversations.IConversationFacade chat, IUnitOfWork uow, ActivityRecorder activity) : IModerationFacade
{
    public async Task<Result<int>> ReportAsync(Actor actor, ReportKind kind, string target, string reason, int? conversationId = null, int? messageId = null, CancellationToken ct = default)
    {
        if (actor.AccountId is null && actor.TeamAccountId is null) return new Error(ErrorCodes.Unauthenticated, "Sign in to report content.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500) return new Error(ErrorCodes.Validation, "Describe the problem (max 500 characters).");
        if (!Enum.IsDefined(kind) || string.IsNullOrWhiteSpace(target) || target.Length > 100)
            return new Error(ErrorCodes.Validation, "Choose an item to report.");
        if (kind == ReportKind.GroupMessage)
        {
            if (conversationId is not int cid || messageId is not int mid || !await chat.CanAccessAsync(actor, cid, ct))
                return Guard.Forbidden();
            var message = await conversations.GetMessageAsync(mid, ct);
            if (message is null || message.ConversationId != cid || message.IsSystem || message.DeletedAtUtc != null)
                return Guard.NotFound("Message");
            target = $"message:{mid}";
        }
        else { conversationId = messageId = null; }
        var report = new UserReport { Kind = kind, TargetReference = target, Reason = reason.Trim(), ReporterAccountId = actor.AccountId ?? 0, ConversationId = conversationId, MessageId = messageId, Status = ReportStatus.Open };
        await governance.AddReportAsync(report, ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success(report.Id, "Report sent to Moderators. Reported content is reviewed by a person, not AI.");
    }

    public Task<int> CountOpenReportsAsync(Actor moderator, CancellationToken ct) =>
        moderator.IsAdmin(AdminRole.Moderator) ? governance.CountOpenReportsAsync(ct) : Task.FromResult(0);

    public async Task<IReadOnlyList<ReportDto>> ListReportsAsync(Actor moderator, int page = 1, bool history = false, CancellationToken ct = default)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return [];
        var reports = await governance.ListReportsAsync(history ? null : ReportStatus.Open, (Math.Clamp(page, 1, int.MaxValue / 50) - 1) * 50, ct);
        return await DescribeAsync(reports, ct);
    }

    public async Task<ReportDto?> GetReportAsync(Actor moderator, int id, CancellationToken ct)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return null;
        var report = await governance.GetReportAsync(id, ct);
        return report is null ? null : (await DescribeAsync([report], ct)).Single();
    }

    private async Task<IReadOnlyList<ReportDto>> DescribeAsync(IEnumerable<UserReport> reports, CancellationToken ct)
    {
        var result = new List<ReportDto>();
        var targets = new Dictionary<int, ReportedStartup?>();
        foreach (var r in reports)
        {
            // TargetReference is user-supplied. Resolve a canonical startup profile before offering any action.
            ReportedStartup? target = null;
            const string prefix = "startup:";
            if (r.Kind == ReportKind.Profile && r.TargetReference.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(r.TargetReference.AsSpan(prefix.Length), out var id) && id > 0 && r.TargetReference == $"{prefix}{id}")
            {
                if (!targets.TryGetValue(id, out target))
                {
                    var startup = await startups.GetByIdAsync(id, ct);
                    target = startup is { IsDeleted: false } ? new(id, startup.Name, startup.IsSuspended) : null;
                    targets[id] = target;
                }
            }
            result.Add(new ReportDto(r.Id, r.Kind, r.TargetReference, r.Reason, r.Status, r.CreatedAtUtc, r.ResolutionNote, target));
        }
        return result;
    }

    public async Task<Result<string>> InspectReportedMessageAsync(Actor moderator, int reportId, string reason, CancellationToken ct = default)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return Guard.Forbidden();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length is < 5 or > 500) return new Error(ErrorCodes.Validation, "An investigation reason is required.");
        var report = await governance.GetReportAsync(reportId, ct);
        if (report is null || report.Status != ReportStatus.Open || report.Kind != ReportKind.GroupMessage || report.MessageId is null) return Guard.NotFound("Reported message");
        var message = await conversations.GetMessageAsync(report.MessageId.Value, ct);
        if (message is null || message.ConversationId != report.ConversationId) return Guard.NotFound("Reported message");
        await activity.AuditAsync(moderator, "Restricted content access · reported message only", $"conversation:{message.ConversationId}/message:{message.Id}", reason.Trim(), restrictedContent: true, ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success<string>(message.DeletedAtUtc is not null ? "[deleted by author]" : $"{message.AuthorName}: {message.Body}");
    }

    public async Task<Result> ResolveAsync(Actor moderator, int reportId, bool actioned, string note, CancellationToken ct = default)
    {
        if (!moderator.IsAdmin(AdminRole.Moderator)) return Result.Failure(Guard.Forbidden());
        var report = await governance.GetReportAsync(reportId, ct);
        if (report is null) return Result.Failure(Guard.NotFound("Report"));
        if (report.Status != ReportStatus.Open) return Result.Failure(ErrorCodes.Conflict, "This report has already been resolved.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500) return Result.Failure(ErrorCodes.Validation, "Enter a resolution note of up to 500 characters.");
        note = note.Trim();
        report.Status = actioned ? ReportStatus.Actioned : ReportStatus.Dismissed; report.ResolutionNote = note;
        await activity.AuditAsync(moderator, actioned ? "Actioned report" : "Dismissed report", $"report:{report.Id}", note, ct: ct);
        await uow.SaveChangesAsync(ct);
        return Result.Success("Report resolved.");
    }

    public async Task<IReadOnlyList<AuditDto>> ListAuditAsync(Actor superAdmin, CancellationToken ct = default) =>
        !superAdmin.IsAdmin(AdminRole.SuperAdmin) ? [] :
        (await governance.ListAuditAsync(200, ct)).Select(a => new AuditDto(a.CreatedAtUtc, a.ActorRole, a.Action, a.Target, a.Reason, a.IsRestrictedContentAccess)).ToList();
}
