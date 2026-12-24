using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Facade.Common;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Conversations;


/// <summary>
/// Membership is verified on EVERY read, send, edit and delete (master prompt §10). Team access derives from
/// currently active membership rows, so removal revokes history immediately (FR-052). No AI ever reads chats (FR-107).
/// </summary>
public sealed class ConversationFacade(ConversationAccess access, IConversationRepository conversations, IConnectionRepository connections, IStartupRepository startups,
    IInvestorRepository investors, ITeamAccountRepository team, IUserAccountRepository accounts, IUnitOfWork uow, IClock clock,
    ActivityRecorder activity, IProfileRepository profiles, NameDirectory names, TeamGroupMembership groupMembership, Media.MediaIntake intake) : IConversationFacade
{
    public async Task<bool> CanAccessAsync(Actor actor, int conversationId, CancellationToken ct = default) => (await access.LoadAsync(actor, conversationId, ct)).Kind is not null;

    private const string ClosedReason = "The other party deleted their account. The remaining history is read-only.";

    /// <summary>FR-092/108/147/149: blocks and punitive suspensions disable messaging; ordinary lapse does not.</summary>
    private static string? DisabledReason(ConversationParties parties, MemberKind? blockedBy)
    {
        if (parties.Closed) return ClosedReason;
        if (blockedBy is not null) return "Messaging is paused because one party blocked the other.";
        if (parties.Startup?.IsSuspended == true || parties.Investor?.IsSuspended == true) return "Messaging is disabled while an account is suspended.";
        return null;
    }

    private async Task<MemberKind?> BlockedByAsync(Conversation c, CancellationToken ct) =>
        (await connections.GetBlockAsync(c.StartupId, c.InvestorId, ct))?.BlockedBy;

    private async Task<ConversationSummaryDto> SummaryAsync(Actor actor, Conversation c, ConversationParties parties, string? preview, CancellationToken ct)
    {
        var blockedBy = await BlockedByAsync(c, ct);
        return new(c.Id, parties.Title(actor), c.StartupId, c.InvestorId, preview, MemberRow(actor, c)?.Muted ?? false,
            DisabledReason(parties, blockedBy), parties.Closed, blockedBy, MemberRow(actor, c)?.Archived ?? false);
    }

    public async Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        IReadOnlyList<Conversation> list = actor.IsFounder && actor.StartupId is int sid ? await conversations.ListForStartupAsync(sid, ct)
            : actor.IsInvestor ? await conversations.ListForInvestorAsync(actor.InvestorId!.Value, ct)
            : actor.IsTeamMember ? await conversations.ListForTeamAccountAsync(actor.TeamAccountId!.Value, ct) : [];
        var member = actor.IsTeamMember ? await team.GetByIdAsync(actor.TeamAccountId!.Value, ct) : null;
        var companies = (await startups.GetManyAsync(list.Select(c => c.StartupId).Distinct().ToList(), ct)).ToDictionary(s => s.Id);
        var people = (await investors.GetManyAsync(list.Select(c => c.InvestorId).Distinct().ToList(), ct)).ToDictionary(i => i.Id);
        var result = new List<ConversationSummaryDto>();
        foreach (var c in list)
        {
            var parties = new ConversationParties(companies.GetValueOrDefault(c.StartupId), people.GetValueOrDefault(c.InvestorId));
            if (ConversationAccess.KindFor(actor, c, parties, member) is null) continue;
            var last = await conversations.LatestUserMessageAsync(c.Id, ct);
            string? preview = null;
            if (last is not null)
            {
                var closed = parties.AuthorClosed(last.AuthorKind) || (last.AuthorTeamAccountId is int tid &&
                    (await team.GetByIdAsync(tid, ct))?.Status == TeamAccountStatus.Deleted);
                var author = closed ? "Deleted user" : last.AuthorName;
                preview = last.DeletedAtUtc is not null ? "Message deleted" : $"{author}: {(last.Body.Length > 0 ? last.Body : last.Attachment?.FileName)}";
            }
            result.Add(await SummaryAsync(actor, c, parties, preview, ct));
        }
        return result;
    }

    private static ConversationMember? MemberRow(Actor actor, Conversation c) => c.Members.FirstOrDefault(m => m.RemovedAtUtc == null &&
        ((m.AccountId != null && m.AccountId == actor.AccountId) || (m.TeamAccountId != null && m.TeamAccountId == actor.TeamAccountId)));

    public Task<Result<ConversationDto>> GetAsync(Actor actor, int conversationId, int page = 1, CancellationToken ct = default) =>
        ReadAsync(actor, conversationId, page, null, ct);

    public Task<Result<ConversationDto>> RecentAsync(Actor actor, int conversationId, int? beforeId, CancellationToken ct = default) =>
        ReadAsync(actor, conversationId, null, beforeId, ct);

    private async Task<Result<ConversationDto>> ReadAsync(Actor actor, int conversationId, int? page, int? beforeId, CancellationToken ct)
    {
        var (c, kind, parties) = await access.LoadAsync(actor, conversationId, ct);
        if (c is null || kind is null) return Guard.Forbidden("You are not a participant in this conversation.");
        var now = clock.UtcNow;
        IReadOnlyList<Message> messages;
        int? older = null;
        if (page is int legacyPage)
            messages = await conversations.ListMessagesAsync(c.Id, (int)Math.Clamp(((long)legacyPage - 1) * 200, 0, int.MaxValue), 200, ct);
        else
        {
            const int pageSize = 50;
            var recent = await conversations.RecentMessagesAsync(c.Id, beforeId, pageSize + 1, ct);
            messages = recent.Take(pageSize).Reverse().ToList();
            if (recent.Count > pageSize) older = messages[0].Id;
        }
        var (startup, investor) = parties;
        var roster = (await team.ListForStartupAsync(c.StartupId, readOnly: true, ct)).ToDictionary(t => t.Id);
        var photoA = await profiles.PhotoIdsForAccountsAsync(messages.Where(m => m.AuthorAccountId != null).Select(m => m.AuthorAccountId!.Value).Distinct().ToList(), ct);
        var photoT = await profiles.PhotoIdsForTeamAsync(messages.Where(m => m.AuthorTeamAccountId != null).Select(m => m.AuthorTeamAccountId!.Value).Distinct().ToList(), ct);
        var summary = await SummaryAsync(actor, c, parties, null, ct);
        var dtos = messages.Select(m =>
        {
            var mine = (m.AuthorAccountId != null && m.AuthorAccountId == actor.AccountId) || (m.AuthorTeamAccountId != null && m.AuthorTeamAccountId == actor.TeamAccountId);
            var deleted = m.DeletedAtUtc is not null;
            var closed = parties.AuthorClosed(m.AuthorKind) || (m.AuthorTeamAccountId is int tid && !roster.ContainsKey(tid));
            var author = closed ? "Deleted user" : m.AuthorName;
            var body = m.IsSystem && closed ? "Activity from a deleted account." : m.Body;
            // Legacy join notices stored a display name directly in the system text.
            if (m.IsSystem && body.EndsWith(" joined the conversation.", StringComparison.Ordinal)
                && !roster.Values.Any(t => body.StartsWith(t.FullName + " (", StringComparison.Ordinal)))
                body = "A team member joined the conversation.";
            var canChange = mine && !m.IsSystem && !deleted && !parties.Closed;
            return new MessageDto(m.Id, m.IsSystem ? "RiseUp" : author, deleted ? "" : body, m.SentAtUtc, mine, m.IsSystem, m.EditedAtUtc is not null, deleted,
                canChange && summary.DisabledReason is null && now - m.SentAtUtc < BusinessRules.MessageEditWindow, canChange,
                closed ? null : m.AuthorAccountId is int pa && photoA.TryGetValue(pa, out var p1) ? UrlRewrite.Media(p1) : m.AuthorTeamAccountId is int pt && photoT.TryGetValue(pt, out var p2) ? UrlRewrite.Media(p2) : null,
                deleted ? null : m.AttachmentId, deleted ? null : m.Attachment?.FileName);
        }).ToList();
        var members = new List<string>();
        foreach (var m in c.Members.Where(m => m.RemovedAtUtc == null && !parties.AuthorClosed(m.Kind)))
        {
            if (m.Kind == MemberKind.Owner) members.Add($"{(await accounts.GetByIdAsync(m.AccountId!.Value, ct))?.DisplayName} (owner)");
            else if (m.Kind == MemberKind.Investor) members.Add($"{investor?.DisplayName} (investor)");
            else if (m.TeamAccountId is int tid && roster.TryGetValue(tid, out var member)) members.Add($"{member.FullName} (team)");
        }
        // FR-016/041: contact details only for the two connected principals, never for team members.
        string? email = null, phone = null;
        if (!parties.Closed && kind is (MemberKind.Owner or MemberKind.Investor))
        {
            var otherId = kind == MemberKind.Owner ? investor?.AccountId : startup?.OwnerAccountId;
            if (otherId is int oid && await accounts.GetByIdAsync(oid, ct) is { DeletedAtUtc: null } other) { email = other.Email; phone = other.Phone; }
        }
        return Result.Success(new ConversationDto(summary, members, dtos, email, phone, older));
    }

    public async Task<IReadOnlyList<ChatPeer>> TypingPeersAsync(Actor actor, int conversationId, CancellationToken ct = default)
    {
        var (c, kind, parties) = await access.LoadAsync(actor, conversationId, ct);
        if (c is null || kind is null || DisabledReason(parties, await BlockedByAsync(c, ct)) is not null) return [];
        var activeTeam = (await team.ListForStartupAsync(c.StartupId, readOnly: true, ct))
            .Where(t => t.Status == TeamAccountStatus.Active).ToDictionary(t => t.Id);
        var peers = new List<ChatPeer>();
        foreach (var m in c.Members.Where(m => m.RemovedAtUtc == null))
        {
            if (m.AccountId is int id && id != actor.AccountId) peers.Add(new($"a:{id}", 0));
            if (m.TeamAccountId is int tid && tid != actor.TeamAccountId && activeTeam.TryGetValue(tid, out var t))
                peers.Add(new($"t:{tid}", t.SessionVersion));
        }
        return peers;
    }

    public Task<Result<MessageDto>> SendAsync(Actor actor, int conversationId, string body, CancellationToken ct = default) =>
        SendAsync(actor, conversationId, body, null, ct);

    public async Task<Result<MessageDto>> SendAsync(Actor actor, int conversationId, string body, Media.UploadedFile? attachment, CancellationToken ct)
    {
        if (body.Length > BusinessRules.MessageMax || (string.IsNullOrWhiteSpace(body) && attachment is null))
            return new Error(ErrorCodes.Validation, "Write a message, attach a file, or both. Text can be up to 2,000 characters.");
        Entities.Media.MediaAsset? asset = null;
        if (attachment is not null)
        {
            var (initial, sender, initialParties) = await access.LoadAsync(actor, conversationId, ct);
            if (initial is null || sender is null) return Guard.Forbidden();
            if (DisabledReason(initialParties, await BlockedByAsync(initial, ct)) is { } disabled)
                return new Error(ErrorCodes.MessagingDisabled, disabled);
            var accepted = await intake.AcceptAsync(MediaKind.ChatAttachment, attachment, initial.StartupId, actor.AccountId, actor.TeamAccountId, ct);
            if (accepted.IsFailure) return accepted.Error;
            asset = accepted.Value;
        }

        // Do not hold a transaction open during scanning. Membership, mute state, the
        // message and notifications must agree at the time delivery commits.
        await using var tx = await uow.BeginTransactionAsync(ct);
        var (c, kind, parties) = await access.LoadForDeliveryAsync(actor, conversationId, ct);
        if (c is null || kind is null || (asset is not null && asset.OwnerStartupId != c.StartupId))
            return Guard.Forbidden("You are not a participant in this conversation.");
        if (DisabledReason(parties, await BlockedByAsync(c, ct)) is { } reason) return new Error(ErrorCodes.MessagingDisabled, reason);
        var now = clock.UtcNow;
        var authorName = await names.CurrentNameAsync(actor, ct);
        var m = new Message { ConversationId = c.Id, AuthorKind = kind.Value, AuthorAccountId = actor.AccountId,
            AuthorTeamAccountId = actor.TeamAccountId, AuthorName = authorName, Body = body.Trim(), SentAtUtc = now, Attachment = asset };
        await conversations.AddMessageAsync(m, ct);
        foreach (var member in c.Members.Where(x => x.RemovedAtUtc == null && !x.Muted && !(x.AccountId != null && x.AccountId == actor.AccountId) && !(x.TeamAccountId != null && x.TeamAccountId == actor.TeamAccountId)))
        {
            if (member.AccountId is int aid) await activity.NotifyAccountAsync(aid, $"New message from {authorName}.", $"/conversations/{c.Id}#msgs", ct);
            else if (member.TeamAccountId is int tid) await activity.NotifyTeamAsync(tid, $"New message from {authorName}.", $"/conversations/{c.Id}#msgs", ct);
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success(new MessageDto(m.Id, m.AuthorName, m.Body, now, true, false, false, false, true, true, AttachmentId: m.AttachmentId, FileName: m.Attachment?.FileName));
    }

    public Task<Result> EditAsync(Actor actor, int messageId, string body, CancellationToken ct = default) =>
        EditAsync(actor, messageId, body, null, ct);

    public async Task<Result> EditAsync(Actor actor, int messageId, string body, int? expectedConversationId, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var m = await conversations.GetMessageAsync(messageId, ct);
        if (m is null || (expectedConversationId.HasValue && expectedConversationId != m.ConversationId)) return Result.Failure(Guard.NotFound("Message"));
        var (c, kind, parties) = await access.LoadAsync(actor, m.ConversationId, ct);
        var mine = (m.AuthorAccountId != null && m.AuthorAccountId == actor.AccountId) || (m.AuthorTeamAccountId != null && m.AuthorTeamAccountId == actor.TeamAccountId);
        if (c is null || kind is null || m.IsSystem || !mine || m.DeletedAtUtc is not null) return Result.Failure(Guard.Forbidden("You can only edit your own messages."));
        if (DisabledReason(parties, await BlockedByAsync(c, ct)) is { } reason)
            return Result.Failure(ErrorCodes.MessagingDisabled, reason);
        if (clock.UtcNow - m.SentAtUtc >= BusinessRules.MessageEditWindow) return Result.Failure(ErrorCodes.EditWindowClosed, "Messages can only be edited for 15 minutes.");
        if ((string.IsNullOrWhiteSpace(body) && m.AttachmentId is null) || body.Length > BusinessRules.MessageMax) return Result.Failure(ErrorCodes.Validation, "Add message text or keep the attached file. Text can be up to 2,000 characters.");
        m.Body = body.Trim(); m.EditedAtUtc = clock.UtcNow;
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Message edited.");
    }

    public Task<Result> DeleteAsync(Actor actor, int messageId, CancellationToken ct = default) =>
        DeleteAsync(actor, messageId, null, ct);

    public async Task<Result> DeleteAsync(Actor actor, int messageId, int? expectedConversationId, CancellationToken ct)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var m = await conversations.GetMessageAsync(messageId, ct);
        if (m is null || (expectedConversationId.HasValue && expectedConversationId != m.ConversationId)) return Result.Failure(Guard.NotFound("Message"));
        var (c, kind, parties) = await access.LoadAsync(actor, m.ConversationId, ct);
        var mine = (m.AuthorAccountId != null && m.AuthorAccountId == actor.AccountId) || (m.AuthorTeamAccountId != null && m.AuthorTeamAccountId == actor.TeamAccountId);
        if (c is null || kind is null || m.IsSystem || !mine) return Result.Failure(Guard.Forbidden("You can only delete your own messages."));
        if (parties.Closed)
            return Result.Failure(ErrorCodes.MessagingDisabled, ClosedReason);
        if (m.DeletedAtUtc is not null) return Result.Success("Message already deleted.");
        m.DeletedAtUtc = clock.UtcNow;
        await activity.AuditAsync(actor, "Deleted own message for everyone", $"conversation:{c.Id}/message:{m.Id}", "author request", ct: ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Message deleted for everyone.");
    }

    /// <summary>FR-048–052: owner-only assignment; new members see full history; investor is notified; removal is immediate.</summary>
    public async Task<Result> SetTeamMembersAsync(Actor owner, int conversationId, IReadOnlyCollection<int> teamAccountIds, CancellationToken ct = default)
    {
        await using var tx = await uow.BeginTransactionAsync(ct);
        var (c, kind, parties) = await access.LoadAsync(owner, conversationId, ct);
        if (c is null || kind != MemberKind.Owner) return Result.Failure(Guard.Forbidden("Only the Main Startup Owner can manage members."));
        if (parties.Closed)
            return Result.Failure(ErrorCodes.MessagingDisabled, ClosedReason);
        var eligible = (await team.ListForStartupAsync(c.StartupId, readOnly: false, ct)).Where(t => t.Status == TeamAccountStatus.Active).ToDictionary(t => t.Id);
        var selected = teamAccountIds.ToHashSet();
        if (selected.Any(id => !eligible.ContainsKey(id))) return Result.Failure(ErrorCodes.Validation, "Only your active team accounts can be added.");
        foreach (var m in c.Members.Where(m => m.Kind == MemberKind.Team && m.RemovedAtUtc == null && !selected.Contains(m.TeamAccountId!.Value)))
        {
            m.RemovedAtUtc = clock.UtcNow;
            if (eligible.TryGetValue(m.TeamAccountId!.Value, out var t) && t.GroupMode == TeamGroupMode.All)
                t.GroupMode = TeamGroupMode.AllExcept;
        }
        foreach (var id in selected.Where(id => !c.Members.Any(m => m.TeamAccountId == id && m.RemovedAtUtc == null)))
            await groupMembership.AddAsync(c, eligible[id], ct);
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success("Membership updated.");
    }

    /// <summary>FR-091–093: blocking pauses messaging and prevents new requests; the connection itself is never closed.</summary>
    public async Task<Result> SetBlockedAsync(Actor actor, int conversationId, bool blocked, CancellationToken ct = default)
    {
        var (c, kind, parties) = await access.LoadAsync(actor, conversationId, ct);
        if (c is null || kind is not (MemberKind.Owner or MemberKind.Investor)) return Result.Failure(Guard.Forbidden());
        if (parties.Closed)
            return Result.Failure(ErrorCodes.MessagingDisabled, ClosedReason);
        var existing = await connections.GetBlockAsync(c.StartupId, c.InvestorId, ct);
        if (existing is not null && existing.BlockedBy != kind)
            return Result.Failure(Guard.Forbidden("Only the party who placed this block can change it."));
        if (blocked && existing is null)
        {
            await connections.AddBlockAsync(new BlockRelationship { StartupId = c.StartupId, InvestorId = c.InvestorId, BlockedBy = kind.Value }, ct);
            foreach (var r in await connections.ListPendingForStartupAsync(c.StartupId, ct))
                if (r.InvestorId == c.InvestorId) { r.Status = RequestStatus.Cancelled; r.DecidedAtUtc = clock.UtcNow; r.DecisionNote = "blocked"; }
        }
        if (!blocked && existing is not null) connections.RemoveBlock(existing);
        await uow.SaveChangesAsync(ct);
        return Result.Success(blocked ? "Blocked. Messaging and shared document access are paused. You can still revoke grants in the library." : "Unblocked. Messaging and existing document grants resume if eligible.");
    }

    public async Task<Result> SetArchivedAsync(Actor actor, int conversationId, bool archived, CancellationToken ct = default)
    {
        var (conversation, kind, _) = await access.LoadAsync(actor, conversationId, ct);
        if (conversation is null || kind is null || MemberRow(actor, conversation) is not { } member)
            return Result.Failure(Guard.Forbidden());
        member.Archived = archived;
        await uow.SaveChangesAsync(ct);
        return Result.Success(archived ? "Moved to Archived. Your notification settings are unchanged." : "Moved to Inbox.");
    }

    public async Task<Result> SetMutedAsync(Actor actor, int conversationId, bool muted, CancellationToken ct = default)
    {
        var (c, kind, _) = await access.LoadAsync(actor, conversationId, ct);
        if (c is null || kind is null) return Result.Failure(Guard.Forbidden());
        var row = MemberRow(actor, c);
        if (row is not null) row.Muted = muted;
        await uow.SaveChangesAsync(ct);
        return Result.Success(muted ? "Muted." : "Unmuted.");
    }
}
