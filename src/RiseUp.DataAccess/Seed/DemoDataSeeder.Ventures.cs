using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Media;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Pitching;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Wallets;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private async Task SeedVentureAsync(int n, Startup s, UserAccount founder, InvestorProfile[] investors,
        int featuredInvestor, TokenPackage credits, string hash, DateTime now, CancellationToken ct)
    {
        var v = Ventures[n % Ventures.Length];
        db.Startups.Attach(s);
        var portrait = await NetworkArtAsync($"portrait-{Portraits[(n + 3) % Portraits.Length].Portrait}.jpg", MediaKind.ProfilePhoto, s.Id, founder.Id, null, ct);
        var logo = await NetworkArtAsync($"logo-{v.Logo}.jpg", MediaKind.StartupLogo, s.Id, founder.Id, null, ct);
        var cover = await NetworkArtAsync($"field-{v.Field}.jpg", MediaKind.StartupCover, s.Id, founder.Id, null, ct);
        var image = await NetworkArtAsync($"field-{v.Field}.jpg", MediaKind.PostImage, s.Id, founder.Id, null, ct);
        var founderLogo = await NetworkArtAsync($"logo-{v.Logo}.jpg", MediaKind.ProfileLogo, s.Id, founder.Id, null, ct);
        TeamAccount? team = null;
        if (n % 5 == 0)
        {
            team = new TeamAccount { StartupId = s.Id, FullName = PersonName(FounderCount + InvestorCount + n / 5),
                Username = $"network.ops{n + 1:D3}", Email = DemoEmail("team", n), Designation = "Operations lead", PasswordHash = hash,
                Status = TeamAccountStatus.Active, GroupMode = TeamGroupMode.All, CreatedAtUtc = now.AddDays(-70) };
            db.TeamAccounts.Add(team);
        }
        var deck = await PdfAsync("Pilot-brief.pdf", $"{s.Name} pilot brief", [s.Tagline, $"Pilot location: {s.Location}", $"Active {v.Unit}: {17 + n * 3}"], s.Id, founder.Id, ct);
        await db.SaveChangesAsync(ct);
        s.LogoMediaId = logo.Id;
        s.CoverMediaId = cover.Id;
        db.MemberProfiles.Add(new MemberProfile { AccountId = founder.Id, PhotoMediaId = portrait.Id, ReviewedPortraitId = portrait.Id, LogoMediaId = founderLogo.Id,
            Headline = $"Founder of {s.Name}", Location = s.Location, Bio = $"I work with {v.Unit} in {s.Location} to {v.Work}." });
        if (team is not null)
        {
            var teamPhoto = await NetworkArtAsync("portrait-rafi.jpg", MediaKind.ProfilePhoto, null, null, team.Id, ct);
            await db.SaveChangesAsync(ct);
            db.MemberProfiles.Add(new() { TeamAccountId = team.Id, PhotoMediaId = teamPhoto.Id, Headline = $"Operations lead · {s.Name}", Location = s.Location });
        }
        var pitch = new PitchPackage { StartupId = s.Id, AskAmountBdt = s.FundingGoalBdt, ValuationBdt = 5 * s.FundingGoalBdt,
            MinTicketBdt = 250_000, Instrument = FundingInstrument.Safe, DiscountPercent = 15, RunwayMonths = 18,
            Highlights = $"Pilot in {s.Location}\n{17 + n * 3} active {v.Unit}",
            Slides = [new() { Position = 0, Title = s.Name, Body = s.Tagline }, new() { Position = 1, Title = "Pilot results", Body = $"{17 + n * 3} active {v.Unit}." },
                new() { Position = 2, Title = "Expansion", Body = $"We are raising {Framework.Taka.Format(s.FundingGoalBdt)} for our next two districts." }],
            Team = [new() { Name = founder.FullName, Role = "Founder" }], Faq = [new() { Question = "Where is the pilot?", Answer = s.Location }],
            UseOfFunds = [new() { Label = "Product", Percent = 60 }, new() { Label = "Field operations", Percent = 40 }],
            Documents = [new() { Label = "Pilot brief", MediaId = deck.Id, AllowDownload = true }] };
        db.PitchPackages.Add(pitch);
        var (category, title, caption) = (n % 4) switch
        {
            0 => (PostCategory.Milestones, $"{s.Name} welcomes its next pilot group", $"{17 + n * 3} {v.Unit} now use our service in {s.Location}. This month we are measuring repeat use."),
            1 => (PostCategory.Products, $"Inside the latest {s.Name} release", $"We built a simpler first-week checklist after listening to {v.Unit} in {s.Location}."),
            2 => (PostCategory.Hiring, $"{s.Name} is hiring a field coordinator", $"The new coordinator will support onboarding and training for {v.Unit} around {s.Location}."),
            _ => (PostCategory.Announcements, $"Meet the {s.Name} pilot team", $"We are hosting an open afternoon in {s.Location} to hear what local {v.Unit} need next.")
        };
        var post = Publication(s.Id, category, title, caption, image.Id);
        post.CreatedAtUtc = now.AddDays(-1 - n % 26);
        post.PublishedAtUtc = post.CreatedAtUtc;
        db.Posts.Add(post);
        // Four vertical field films have matching artwork. Other sectors get a field photograph.
        if (n < 40 && Stories.Any(story => story.Key == v.Field))
        {
            var video = await NetworkArtAsync($"reel-{v.Field}.mp4", MediaKind.PostVideo, s.Id, founder.Id, null, ct);
            var poster = await NetworkArtAsync($"reel-{v.Field}.jpg", MediaKind.VideoPoster, s.Id, founder.Id, null, ct);
            await db.SaveChangesAsync(ct);
            var pitchVideo = await NetworkArtAsync($"reel-{v.Field}.mp4", MediaKind.PitchVideo, s.Id, founder.Id, null, ct);
            var pitchPoster = await NetworkArtAsync($"field-{v.Field}.jpg", MediaKind.VideoPoster, s.Id, founder.Id, null, ct);
            await db.SaveChangesAsync(ct);
            pitch.PitchVideoId = pitchVideo.Id;
            pitch.PitchPosterId = pitchPoster.Id;
            db.Posts.Add(Publication(s.Id, PostCategory.Reel, $"A field visit with {s.Name}", $"The team's work with {v.Unit} in {s.Location}.", poster.Id, video));
        }
        await db.SaveChangesAsync(ct);

        var partner = investors[n % investors.Length];
        var reviewer = investors[(n + 8) % investors.Length];
        var decided = investors[(n + 16) % investors.Length];
        var accepted = Pitch(partner.Id, RequestStatus.Accepted, 36);
        var pending = Pitch(reviewer.Id, RequestStatus.Pending, 3);
        var closed = Pitch(decided.Id, n % 3 == 0 ? RequestStatus.Expired : RequestStatus.Rejected, 24);
        ConnectionRequest Pitch(int investorId, RequestStatus status, int age)
        {
            var sent = now.AddDays(-age);
            return new() { StartupId = s.Id, InvestorId = investorId, Type = RequestType.Pitch, Status = status, Message = $"{s.Name} is expanding its {s.Location} pilot. Our brief includes retention, the operating plan and the next funding milestone.",
                SentAtUtc = sent, CreatedAtUtc = sent, ExpiresAtUtc = sent.AddDays(14), DecidedAtUtc = status switch
                { RequestStatus.Pending => null, RequestStatus.Expired => sent.AddDays(14), _ => sent.AddDays(1 + n % 6) },
                TokenBucket = TokenBucket.Welcome, PackageVersion = pitch.PackageVersion, AttachedDocumentIds = pitch.Documents[0].Id.ToString(),
                IdempotencyKey = $"network:pitch:{s.Id}:{investorId}" };
        }
        var sentPitches = new List<ConnectionRequest> { accepted, pending, closed };
        if (n < 8) sentPitches.Add(Pitch(featuredInvestor, n % 4 == 0 ? RequestStatus.Expired : RequestStatus.Rejected, 20 + n));
        db.ConnectionRequests.AddRange(sentPitches);
        if (n % 4 == 0)
        {
            var inviter = investors[(n + 24) % investors.Length];
            var invited = now.AddDays(-1 - n / investors.Length);
            db.ConnectionRequests.Add(new() { Type = RequestType.Invitation, StartupId = s.Id, InvestorId = inviter.Id,
                Message = $"Could we explore the next steps for {s.Name}?", Status = RequestStatus.Pending,
                SentAtUtc = invited, CreatedAtUtc = invited, ExpiresAtUtc = invited.AddDays(14), IdempotencyKey = $"network:invite:{s.Id}" });
            db.InvitationDailyCounters.Add(new() { InvestorId = inviter.Id, DhakaDate = DateOnly.FromDateTime(Framework.Time.DhakaTime.ToDhaka(invited)), Count = 1 });
        }
        var group = new Conversation { StartupId = s.Id, InvestorId = partner.Id, CreatedAtUtc = accepted.DecidedAtUtc!.Value };
        group.Members.Add(new() { Kind = MemberKind.Owner, AccountId = founder.Id, AddedAtUtc = group.CreatedAtUtc });
        group.Members.Add(new() { Kind = MemberKind.Investor, AccountId = partner.AccountId, AddedAtUtc = group.CreatedAtUtc });
        if (team is not null) group.Members.Add(new() { Kind = MemberKind.Team, TeamAccountId = team.Id, AddedAtUtc = group.CreatedAtUtc });
        db.Conversations.Add(group);
        await db.SaveChangesAsync(ct);

        db.Connections.Add(new() { StartupId = s.Id, InvestorId = partner.Id, ConversationId = group.Id, CreatedAtUtc = group.CreatedAtUtc });
        db.Messages.AddRange(new Message { ConversationId = group.Id, AuthorKind = MemberKind.Investor, AuthorAccountId = partner.AccountId,
            AuthorName = partner.DisplayName, Body = $"Which {v.Unit} are returning most often?", SentAtUtc = now.AddDays(-2) },
            new Message { ConversationId = group.Id, AuthorKind = MemberKind.Owner, AuthorAccountId = founder.Id, AuthorName = founder.DisplayName,
                Body = "Our earliest pilot group has the highest repeat use. Let's review the breakdown together.", SentAtUtc = now.AddDays(-1) });
        db.Meetings.Add(new Meeting { ConversationId = group.Id, ProposedByKind = MemberKind.Investor, ProposedByAccountId = partner.AccountId,
            ProposedByName = partner.DisplayName, Agenda = $"Review {s.Name}'s pilot results", Slot1Utc = now.AddDays(2),
            Status = MeetingStatus.Proposed, CreatedAtUtc = now.AddDays(-1) });
        db.Shortlist.Add(new() { StartupId = s.Id, InvestorId = reviewer.Id, Stage = ShortlistStage.PitchReceived, Note = $"Review the {s.Location} pilot economics." });
        db.PitchEngagements.Add(new() { RequestId = pending.Id, OpenedAtUtc = now.AddDays(-2), SlidesViewedMask = 3, DocumentsViewed = pitch.Documents[0].Id.ToString() });
        db.PitchQuestions.Add(new() { RequestId = pending.Id, AskedByAccountId = reviewer.AccountId, AskerName = reviewer.DisplayName,
            Text = $"How many {v.Unit} use the service weekly?", CreatedAtUtc = now.AddDays(-2) });
        pending.InfoRequestedAtUtc = now.AddDays(-1);
        pending.InfoRequestMessage = "Please share the pilot cohort breakdown.";
        db.PitchInfoItems.AddRange(new PitchInfoItem { RequestId = pending.Id, Prompt = pending.InfoRequestMessage, CreatedAtUtc = now.AddDays(-1) },
            new PitchInfoItem { RequestId = pending.Id, Prompt = "Where was the pilot run?", ReplyText = s.Location,
                CreatedAtUtc = now.AddDays(-1), AnsweredAtUtc = now.AddHours(-8) });
        db.Notifications.Add(new() { RecipientAccountId = founder.Id, Text = $"{reviewer.DisplayName} requested more information on your pitch.", Link = $"/pitch-room/{pending.Id}" });
        db.PostReactions.Add(new() { ActorAccountId = partner.AccountId, PostId = post.Id });
        db.PostComments.Add(new() { AuthorAccountId = reviewer.AccountId, AuthorName = reviewer.DisplayName, Depth = 1, PostId = post.Id,
            Body = $"Which district is next after {s.Location}?" });
        db.SavedPosts.Add(new() { AccountId = reviewer.AccountId, PostId = post.Id });
        db.PitchDrafts.Add(new() { StartupId = s.Id, Text = $"We are preparing the next expansion update for {s.Name}." });
        var promoted = n % 7 == 0;
        var order = new PaymentOrder { OrderNumber = $"DEMO-NET-{n + 1:D3}", StartupId = s.Id, PackageId = credits.Id,
            TokensSnapshot = credits.Tokens, PriceBdtSnapshot = credits.PriceBdt, Status = PaymentStatus.Paid, CreditedAtUtc = now.AddDays(-20),
            ProviderTransactionId = $"SBX-NET-{n + 1:D3}", Method = new[] { "bKash", "Nagad", "Rocket", "Upay", "Bangla QR" }[n % 5] + " (sandbox)", CreatedAtUtc = now.AddDays(-20) };
        db.PaymentOrders.Add(order);
        db.Wallets.Add(new() { StartupId = s.Id, WelcomeBalance = 20 - sentPitches.Count, PurchasedBalance = credits.Tokens - (promoted ? 7 : 0) });
        void Ledger(int amount, TokenBucket bucket, string key, string text, DateTime date) =>
            db.TokenLedger.Add(new() { StartupId = s.Id, Amount = amount, Bucket = bucket, Reference = key, IdempotencyKey = key, Description = text, CreatedAtUtc = date });
        Ledger(20, TokenBucket.Welcome, $"welcome:{s.Id}", "Welcome grant (first verification)", now.AddDays(-110));
        foreach (var request in sentPitches)
            Ledger(-1, TokenBucket.Welcome, $"pitch:{request.IdempotencyKey}", "Pitch delivered", request.SentAtUtc);
        Ledger(credits.Tokens, TokenBucket.Purchased, $"order:{order.ProviderTransactionId}", "Sandbox credit purchase", order.CreatedAtUtc);
        if (promoted)
        {
            db.Promotions.Add(new() { StartupId = s.Id, PostId = post.Id, Status = PromotionStatus.Active, Days = 3, CostTokens = 7,
                RemainingSeconds = 172800, StartedAtUtc = now.AddDays(-1), LastTickUtc = now, Impressions = 120 + n, Clicks = 9 + n / 8 });
            Ledger(-7, TokenBucket.Purchased, $"promo:network:{post.Id}", "Three-day post promotion", now.AddDays(-1));
        }
        await db.SaveChangesAsync(ct);
        if (team is not null)
            await SeedWorkspaceExamplesAsync(n, s, founder, team, partner, group, pending, order, now, ct);
    }
}
