using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Startups;

namespace RiseUp.Facade.Common;

/// <summary>Chats, attachments and meetings use the same current account and group membership.</summary>
public sealed class ConversationAccess(IConversationRepository conversations, IStartupRepository startups,
    IInvestorRepository investors, ITeamAccountRepository team)
{
    internal async Task<(Conversation? Chat, MemberKind? Kind, ConversationParties Parties)> LoadAsync(
        Actor actor, int id, CancellationToken ct)
    {
        var chat = await conversations.GetWithMembersAsync(id, ct);
        if (chat is null) return (null, null, new(null, null));
        var parties = await ConversationParties.LoadAsync(chat, startups, investors, ct);
        var member = actor.IsTeamMember ? await team.GetByIdAsync(actor.TeamAccountId!.Value, ct) : null;
        return (chat, KindFor(actor, chat, parties, member), parties);
    }

    // A file scan can outlive the sender's membership. Read current rows outside EF's
    // tracking cache, including recipients who muted or left while the scan ran.
    internal async Task<(Conversation? Chat, MemberKind? Kind, ConversationParties Parties)> LoadForDeliveryAsync(
        Actor actor, int id, CancellationToken ct)
    {
        var chat = await conversations.GetDeliverySnapshotAsync(id, ct);
        if (chat is null) return (null, null, new(null, null));
        var startup = (await startups.GetManyAsync([chat.StartupId], ct)).SingleOrDefault();
        var investor = (await investors.GetManyAsync([chat.InvestorId], ct)).SingleOrDefault();
        var parties = new ConversationParties(startup, investor);
        var roster = (await team.ListForStartupAsync(chat.StartupId, readOnly: true, ct))
            .Where(t => t.Status == TeamAccountStatus.Active).ToDictionary(t => t.Id);
        chat.Members.RemoveAll(m => m.Kind switch
        {
            MemberKind.Owner => m.AccountId != startup?.OwnerAccountId,
            MemberKind.Investor => m.AccountId != investor?.AccountId,
            _ => m.TeamAccountId is not int tid || !roster.ContainsKey(tid)
        });
        var member = actor.TeamAccountId is int teamId ? roster.GetValueOrDefault(teamId) : null;
        return (chat, KindFor(actor, chat, parties, member), parties);
    }

    internal static MemberKind? KindFor(Actor actor, Conversation chat, ConversationParties parties, TeamAccount? member)
    {
        if (actor.IsFounder && actor.StartupId == chat.StartupId && !parties.StartupClosed &&
            parties.Startup?.OwnerAccountId == actor.AccountId && HasAccount(chat, MemberKind.Owner, actor.AccountId!.Value))
            return MemberKind.Owner;
        if (actor.IsInvestor && actor.AccountId is int account && actor.InvestorId == chat.InvestorId && !parties.InvestorClosed &&
            parties.Investor?.AccountId == account && HasAccount(chat, MemberKind.Investor, account))
            return MemberKind.Investor;
        if (actor.IsTeamMember && actor.StartupId == chat.StartupId && !parties.StartupClosed &&
            member is { Status: TeamAccountStatus.Active } && member.StartupId == chat.StartupId && member.Id == actor.TeamAccountId &&
            chat.Members.Any(m => m.Kind == MemberKind.Team && m.TeamAccountId == member.Id && m.RemovedAtUtc == null))
            return MemberKind.Team;
        return null;
    }

    private static bool HasAccount(Conversation chat, MemberKind kind, int accountId) =>
        chat.Members.Any(m => m.Kind == kind && m.AccountId == accountId && m.RemovedAtUtc == null);
}
