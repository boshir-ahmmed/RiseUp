using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Media;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private async Task SeedWorkspaceExamplesAsync(int n, Startup startup, UserAccount owner, TeamAccount team,
        InvestorProfile partner, Conversation group, ConnectionRequest pending, PaymentOrder order, DateTime now, CancellationToken ct)
    {
        var brief = MinimalPdf($"{startup.Name} - operating review", ["Fictional demonstration data.",
            $"Field office: {startup.Location}", "The first pilot cohort has completed its monthly review."]);
        var libraryKey = await SavePrivateAsync(new MemoryStream(brief), "Operating-review.pdf", ct);
        var document = new PrivateDocument { StartupId = startup.Id, Kind = DocumentKind.Supporting, FileName = "Operating-review.pdf",
            StorageKey = libraryKey, SizeBytes = brief.Length, ScanStatus = ScanStatus.Clean };
        db.PrivateDocuments.Add(document);

        async Task<MediaAsset> Attachment(MediaKind kind) => new() { Kind = kind, ContentType = "application/pdf", FileName = "Pilot-summary.pdf",
            OwnerStartupId = startup.Id, OwnerAccountId = owner.Id, SizeBytes = brief.Length, ScanStatus = ScanStatus.Clean,
            StorageKey = await SavePrivateAsync(new MemoryStream(brief), "Pilot-summary.pdf", ct) };
        db.Messages.Add(new Message { ConversationId = group.Id, AuthorKind = MemberKind.Owner, AuthorAccountId = owner.Id,
            AuthorName = owner.DisplayName, Body = "Here is our pilot summary for the meeting.", SentAtUtc = now.AddHours(-5),
            Attachment = await Attachment(MediaKind.ChatAttachment) });
        db.Messages.Add(new Message { ConversationId = group.Id, AuthorKind = MemberKind.Team, AuthorTeamAccountId = team.Id,
            AuthorName = team.FullName, Body = "I can walk through the field numbers on the call.", SentAtUtc = now.AddHours(-4) });
        db.PitchInfoItems.Add(new() { RequestId = pending.Id, Prompt = "Please attach a copy of the operating review.",
            ReplyMedia = await Attachment(MediaKind.PitchInfoAttachment), ReplyText = "Attached is our pilot summary.", AnsweredAtUtc = now.AddHours(-3), CreatedAtUtc = now.AddDays(-1) });
        db.PaymentProviderEvents.Add(new PaymentProviderEvent { OrderId = order.Id, ProviderTransactionId = order.ProviderTransactionId!,
            Result = "Demo payment confirmed", SignatureValid = true, CreatedAtUtc = order.CreditedAtUtc!.Value });
        db.ProfileViewEvents.Add(new() { StartupId = startup.Id, ViewerKey = $"account:{partner.AccountId}", ViewedAtUtc = now.AddDays(-2) });
        startup.ViewCount++;
        if (n % 25 == 0)
        {
            db.NameChangeRequests.Add(new NameChangeRequest { AccountId = owner.Id, FromName = owner.FullName, ToName = owner.FullName + " Ahmed",
                Status = NameChangeStatus.Pending, CreatedAtUtc = now.AddDays(-1) });
            db.OwnershipTransferCases.Add(new OwnershipTransferCase { StartupId = startup.Id, FromAccountId = owner.Id, IncomingOwnerName = team.FullName,
                IncomingOwnerEmail = team.Email, OwnerConsentAtUtc = now.AddDays(-1), Status = TransferStatus.AwaitingIncomingConsent });
            db.PaymentOrders.Add(new PaymentOrder { OrderNumber = $"DEMO-OPEN-{n:D3}", StartupId = startup.Id, PackageId = order.PackageId,
                TokensSnapshot = order.TokensSnapshot, PriceBdtSnapshot = order.PriceBdtSnapshot, Status = PaymentStatus.Pending });
        }
        await db.SaveChangesAsync(ct);
        db.DocumentAccessGrants.Add(new() { DocumentId = document.Id, InvestorId = partner.Id, GrantedAtUtc = now });
        await db.SaveChangesAsync(ct);
    }
}
