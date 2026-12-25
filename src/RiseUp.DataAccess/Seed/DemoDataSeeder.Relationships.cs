using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Pitching;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Time;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private sealed record DemoPair(DemoCompany Company, InvestorProfile Partner, int Slot, Conversation Group);

    private async Task SeedRelationshipsAsync(List<DemoCompany> companies, Dictionary<int, InvestorProfile> partners,
        DateTime now, CancellationToken ct)
    {
        var startupIds = companies.Select(c => c.Startup.Id).ToArray();
        var requests = await db.ConnectionRequests.AsNoTracking().Where(r => startupIds.Contains(r.StartupId))
            .Select(r => new { r.StartupId, r.InvestorId, r.IdempotencyKey, r.Status }).ToListAsync(ct);
        var occupied = requests.Select(r => (r.StartupId, r.InvestorId)).ToHashSet();
        var original = requests.Where(r => r.Status == RequestStatus.Accepted &&
            (r.IdempotencyKey == "seed:r0" || r.IdempotencyKey == $"network:pitch:{r.StartupId}:{r.InvestorId}"))
            .Select(r => (r.StartupId, r.InvestorId)).ToHashSet();
        var blocked = (await db.Blocks.AsNoTracking().Where(b => startupIds.Contains(b.StartupId)).ToListAsync(ct))
            .Select(b => (b.StartupId, b.InvestorId)).ToHashSet();
        var conversations = await db.Conversations.AsNoTracking().Where(c => startupIds.Contains(c.StartupId)).ToListAsync(ct);
        occupied.UnionWith(conversations.Select(c => (c.StartupId, c.InvestorId)));
        var connections = await db.Connections.AsNoTracking().Where(c => startupIds.Contains(c.StartupId)).ToListAsync(ct);
        occupied.UnionWith(connections.Select(c => (c.StartupId, c.InvestorId)));
        var taken = await db.InvestmentRevisions.Select(r => r.ConnectionId).ToHashSetAsync(ct);
        var teams = (await db.TeamAccounts.AsNoTracking().Where(t => startupIds.Contains(t.StartupId) &&
            t.Status == TeamAccountStatus.Active && (t.GroupMode == TeamGroupMode.All || t.GroupMode == TeamGroupMode.AllExcept))
            .ToListAsync(ct)).ToLookup(t => t.StartupId);
        var firstDay = DhakaTime.ToDhakaDate(now.AddDays(-35));
        var counters = await db.InvitationDailyCounters.Where(c => c.DhakaDate >= firstDay)
            .ToDictionaryAsync(c => (c.InvestorId, c.DhakaDate), ct);
        var pairs = new List<DemoPair>();
        foreach (var company in companies)
        {
            var (n, startup, owner) = company;
            var sector = (n % FounderCount) % Ventures.Length;
            void Invite(int index, int slot, int age, bool pending = false)
            {
                if (!partners.TryGetValue(index, out var investor)) return;
                var key = (startup.Id, investor.Id);
                if (occupied.Contains(key) || blocked.Contains(key)) return;
                var sent = now.AddDays(-age).AddMinutes(-(n % 45));
                var day = DhakaTime.ToDhakaDate(sent);
                if (!counters.TryGetValue((investor.Id, day), out var counter))
                {
                    counter = new() { InvestorId = investor.Id, DhakaDate = day, CreatedAtUtc = sent };
                    db.InvitationDailyCounters.Add(counter);
                    counters.Add((investor.Id, day), counter);
                }
                if (counter.Count >= BusinessRules.DailyInvitationLimit) return;
                counter.Count++;
                occupied.Add(key);
                var accepted = sent.AddHours(18 + n % 24);
                db.ConnectionRequests.Add(new()
                {
                    StartupId = startup.Id, InvestorId = investor.Id, Type = RequestType.Invitation, CreatedAtUtc = sent,
                    IdempotencyKey = $"trust:invite:{startup.Id}:{investor.Id}", SentAtUtc = sent,
                    ExpiresAtUtc = sent.Add(BusinessRules.RequestWindow), DecidedAtUtc = pending ? null : accepted,
                    Status = pending ? RequestStatus.Pending : RequestStatus.Accepted,
                    Message = slot switch
                    {
                        1 => $"I work with founders in {startup.Industry}. Could we discuss how {startup.Name} acquires new customers?",
                        2 => $"I can introduce a potential distribution partner in {startup.Location}. Can we review your next milestone?",
                        _ => $"Could we meet to discuss {startup.Name}'s expansion plans and the results from {startup.Location}?"
                    }
                });
                if (pending)
                {
                    db.Notifications.Add(new() { RecipientAccountId = owner.Id, Text = $"{investor.DisplayName} invited you to connect.",
                        Link = "/requests", CreatedAtUtc = sent });
                    return;
                }
                var group = new Conversation { StartupId = startup.Id, InvestorId = investor.Id, CreatedAtUtc = accepted };
                group.Members.Add(new() { Kind = MemberKind.Owner, AccountId = owner.Id, AddedAtUtc = accepted });
                group.Members.Add(new() { Kind = MemberKind.Investor, AccountId = investor.AccountId, AddedAtUtc = accepted });
                foreach (var member in teams[startup.Id])
                    group.Members.Add(new() { Kind = MemberKind.Team, TeamAccountId = member.Id, AddedAtUtc = accepted });
                db.Conversations.Add(group);
                pairs.Add(new(company, investor, slot, group));
            }

            // Rotate through backers in this industry, skipping the original pitch recipient.
            var matches = Enumerable.Range(0, InvestorCount).Where(i => i % Ventures.Length == sector).ToArray();
            var start = n < FounderCount ? n / Ventures.Length + 1 : 0;
            var candidates = Enumerable.Range(start, matches.Length).Select(i => matches[i % matches.Length])
                .Where(i => n >= FounderCount || i != n % InvestorCount).ToArray();
            var next = 0;
            if (n >= FounderCount) Invite(candidates[next++], 0, 23);
            Invite(candidates[next++], 1, 21 + n % 4);
            Invite(candidates[next++], 2, 16 + n % 3);
            Invite(candidates[next], 3, 1 + n % 3, pending: true);
            // The first eight companies already have a pitch history with the featured investor.
            if (n is >= 8 and < 68) Invite(InvestorCount + n % 5, 4, 25 + n % 7);
        }
        await db.SaveChangesAsync(ct);

        var records = new List<(DemoCompany Company, InvestorProfile Partner, int Slot, StartupInvestorConnection Link)>();
        var byCompany = companies.ToDictionary(c => c.Startup.Id);
        var byInvestor = partners.Values.ToDictionary(i => i.Id);
        foreach (var link in connections)
        {
            var key = (link.StartupId, link.InvestorId);
            if (original.Contains(key) && !blocked.Contains(key) && !taken.Contains(link.Id) && byInvestor.TryGetValue(link.InvestorId, out var partner))
                records.Add((byCompany[link.StartupId], partner, 0, link));
        }
        var shortlisted = (await db.Shortlist.AsNoTracking().Where(s => startupIds.Contains(s.StartupId)).ToListAsync(ct))
            .Select(s => (s.StartupId, s.InvestorId)).ToHashSet();
        foreach (var pair in pairs)
        {
            var group = pair.Group;
            var link = new StartupInvestorConnection { StartupId = group.StartupId, InvestorId = group.InvestorId,
                ConversationId = group.Id, CreatedAtUtc = group.CreatedAtUtc };
            db.Connections.Add(link);
            records.Add((pair.Company, pair.Partner, pair.Slot, link));
            AddDiscussion(pair, now);
            if (shortlisted.Add((group.StartupId, group.InvestorId)))
                db.Shortlist.Add(new() { StartupId = group.StartupId, InvestorId = group.InvestorId, Stage = ShortlistStage.InConversation,
                    Note = $"Review the next milestone with {pair.Company.Startup.Name}.", CreatedAtUtc = group.CreatedAtUtc });
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        foreach (var (company, partner, slot, link) in records)
            await AddInvestmentAsync(company, partner, slot, link, now, ct);
        await db.SaveChangesAsync(ct);
    }

    private void AddDiscussion(DemoPair pair, DateTime now)
    {
        var (company, partner, slot, group) = pair;
        var (n, startup, founder) = company;
        var topic = slot switch { 1 => "acquisition costs", 2 => "distribution", 4 => "retention", _ => "the pilot" };
        var question = slot switch
        {
            1 => $"Which channel is bringing {startup.Name} the most repeat customers?",
            2 => $"How much additional demand could the {startup.Location} team handle this month?",
            4 => "Can you separate returning customers from first-time users in the monthly report?",
            _ => $"What changed after the first pilot in {startup.Location}?"
        };
        var answer = slot switch
        {
            1 => $"Referrals now account for {26 + n % 30}% of repeat orders. We are testing a partner channel too.",
            2 => $"We can onboard {8 + n % 24} more partners before the next training cycle.",
            4 => $"Yes. The repeat rate rose from {31 + n % 10}% to {48 + n % 12}% after the onboarding changes.",
            _ => "We shortened onboarding to two visits and introduced weekly check-ins."
        };
        void Say(bool investor, string body, DateTime at) => db.Messages.Add(new Message
        {
            ConversationId = group.Id, AuthorKind = investor ? MemberKind.Investor : MemberKind.Owner,
            AuthorAccountId = investor ? partner.AccountId : founder.Id, AuthorName = investor ? partner.DisplayName : founder.DisplayName,
            SentAtUtc = at, CreatedAtUtc = at, Body = body
        });
        Say(true, question, group.CreatedAtUtc.AddHours(1));
        Say(false, answer, group.CreatedAtUtc.AddHours(4));
        var recent = now.AddHours(-6 - (n + slot * 9) % 80);
        Say(false, $"We have updated the numbers for {startup.Name}. Could we review {topic} this week?", recent);
        Say(true, $"Yes. Please bring the {startup.Location} breakdown so we can agree on next steps.", recent.AddHours(2));
        var when = now.AddDays(1 + (n + slot) % 6);
        var confirmed = (n + slot) % 2 == 0;
        db.Meetings.Add(new Meeting { ConversationId = group.Id, ProposedByKind = MemberKind.Investor, ProposedByAccountId = partner.AccountId,
            ProposedByName = partner.DisplayName, Agenda = $"{startup.Name} · Review {topic}", CreatedAtUtc = recent.AddHours(2),
            Slot1Utc = when, Slot2Utc = when.AddDays(1), ConfirmedSlotUtc = confirmed ? when : null,
            Status = confirmed ? MeetingStatus.Confirmed : MeetingStatus.Proposed });
    }
}
