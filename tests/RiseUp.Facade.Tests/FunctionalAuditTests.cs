using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Pdf;
using PdfSharp.Drawing;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Identity;
using RiseUp.Facade.Media;
using RiseUp.Facade.Pitching;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class FunctionalAuditTests
{
    private const string Note = "We build freight software for Bangladesh shippers and are raising capital to expand our product.";

    [Theory]
    [InlineData("12345", null)]
    [InlineData("+8801112345678", null)]
    [InlineData("01712-345678", "+8801712345678")]
    [InlineData("০১৭১২৩৪৫৬৭৮", "+8801712345678")]
    [InlineData("008801712345678", "+8801712345678")]
    [InlineData("+1 (415) 555-0123", "+14155550123")]
    public void PhoneFormatsAreValidatedAndNormalized(string input, string? expected) => Assert.Equal(expected, ContactPhone.Normalize(input));

    [Fact]
    public async Task DraftStartupCannotSpendCreditsOrPublishPitchUntilPageIsPublished()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var investor = await h.Imran();
        await h.Db(async db => { (await db.Startups.FindAsync(founder.StartupId))!.PublicationStatus = PublicationStatus.Draft; return await db.SaveChangesAsync(); });
        var sent = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value, Note, Guid.NewGuid().ToString())));
        Assert.True(sent.IsFailure);
        Assert.Contains("Publish your startup page", sent.Error.Message);
        Assert.Equal(0, h.Model1.Calls);
        var postId = await h.Db(db => db.Posts.Where(p => p.StartupId == founder.StartupId && p.LiveTitle != null).Select(p => p.Id).FirstAsync());
        var promoted = await h.Run<RiseUp.Facade.Promotions.IPromotionFacade, Result<int>>(f => f.PurchaseAsync(founder, postId, 1));
        Assert.True(promoted.IsFailure);
        Assert.Contains("Publish your startup page", promoted.Error.Message);
        Assert.False(await h.Db(db => db.ConnectionRequests.AnyAsync(r => r.StartupId == founder.StartupId && r.InvestorId == investor.InvestorId)));
    }

    [Fact]
    public async Task AcceptanceResolvesTheNewConversationForItsParticipantsOnly()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var investor = await h.Imran(); var other = await h.Investor();
        var sent = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value, Note, Guid.NewGuid().ToString())));
        Assert.True(sent.IsSuccess, sent.Error.Message);
        Assert.Null(await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(investor, sent.Value)));
        Assert.True((await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(investor, sent.Value, true, null))).IsSuccess);
        var chat = await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(investor, sent.Value));
        Assert.NotNull(chat);
        Assert.Equal(chat, await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(founder, sent.Value)));
        Assert.Null(await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(other, sent.Value)));
    }

    [Fact]
    public async Task PdfDeckShowsActualThreePagesAndRevokesAccessWithThePitch()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var investor = await h.Imran(); var other = await h.Investor();
        using var pdf = new PdfDocument();
        foreach (var color in new[] { XColors.Red, XColors.Green, XColors.Blue })
        { var page = pdf.AddPage(); using var graphics = XGraphics.FromPdfPage(page); graphics.DrawRectangle(new XSolidBrush(color), 20, 20, 300, 300); }
        using var buffer = new MemoryStream(); pdf.Save(buffer, false);
        var file = await h.UploadAsync(buffer.ToArray(), "three-pages.pdf", "application/pdf");
        Assert.True((await h.Run<IPitchPackageFacade, Result>(f => f.SetDeckAsync(founder, file))).IsSuccess);
        var pack = (await h.Run<IPitchPackageFacade, Result<PitchPackageDto>>(f => f.GetOwnAsync(founder))).Value!;
        var mediaId = pack.DeckFile!.MediaId;
        Assert.True((await h.Run<IMediaFacade, Result<PdfPagePreview>>(f => f.DeckPageAsync(investor, mediaId, 1))).IsFailure);
        var sent = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value, Note, Guid.NewGuid().ToString())));
        Assert.True(sent.IsSuccess, sent.Error.Message);
        var pages = new List<byte[]>();
        for (var n = 1; n <= 3; n++)
        {
            var rendered = await h.Run<IMediaFacade, Result<PdfPagePreview>>(f => f.DeckPageAsync(investor, mediaId, n));
            Assert.True(rendered.IsSuccess, rendered.Error.Message);
            Assert.Equal(3, rendered.Value!.PageCount);
            Assert.True(rendered.Value.Png.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71 }));
            pages.Add(rendered.Value.Png);
        }
        Assert.NotEqual(pages[0], pages[1]); Assert.NotEqual(pages[1], pages[2]);
        Assert.True((await h.Run<IMediaFacade, Result<PdfPagePreview>>(f => f.DeckPageAsync(investor, mediaId, 4))).IsFailure);
        Assert.True((await h.Run<IMediaFacade, Result<MediaStream>>(f => f.OpenAsync(investor, mediaId, false))).IsFailure);
        Assert.True((await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(investor, sent.Value, false, "Timing is not right"))).IsSuccess);
        Assert.True((await h.Run<IMediaFacade, Result<PdfPagePreview>>(f => f.DeckPageAsync(investor, mediaId, 1))).IsFailure);
        await h.Db(async db => { (await db.MediaAssets.FindAsync(mediaId))!.ScanStatus = ScanStatus.Pending; return await db.SaveChangesAsync(); });
        Assert.True((await h.Run<IMediaFacade, Result<PdfPagePreview>>(f => f.DeckPageAsync(founder, mediaId, 1))).IsFailure);
    }

    [Fact]
    public async Task AffiliationApprovalIsRequiredForNewPitchesAndPendingAcceptance()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var investor = await h.Imran();
        var sent = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value, Note, Guid.NewGuid().ToString())));
        Assert.True(sent.IsSuccess, sent.Error.Message);
        await h.Db(async db => { (await db.InvestorProfiles.FindAsync(investor.InvestorId))!.AffiliationVerified = false; return await db.SaveChangesAsync(); });
        var enabled = await h.Run<RiseUp.Facade.Investors.IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(investor, true));
        Assert.True(enabled.IsFailure);
        var accepted = await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(investor, sent.Value, true, null));
        Assert.True(accepted.IsFailure);
        Assert.Contains("affiliation", accepted.Error.Message);
        Assert.Null(await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(investor, sent.Value)));
    }

    [Fact]
    public async Task AdminCanPreviewPdfAndSelfieButOtherMembersCannot()
    {
        await using var h = await TestHost.CreateAsync();
        var admin = await h.Admin("verify"); var founder = await h.Founder();
        var application = await h.Db(db => db.VerificationApplications.Include(a => a.Documents).FirstAsync(a => a.Status == VerificationStatus.Pending));
        foreach (var doc in application.Documents)
        {
            var denied = await h.Run<RiseUp.Facade.Verification.IVerificationFacade, Result<PdfPagePreview>>(f => f.PreviewEvidenceAsync(founder, application.Id, doc.Id, 1));
            Assert.True(denied.IsFailure);
            var preview = await h.Run<RiseUp.Facade.Verification.IVerificationFacade, Result<PdfPagePreview>>(f => f.PreviewEvidenceAsync(admin, application.Id, doc.Id, 1));
            Assert.True(preview.IsSuccess, preview.Error.Message);
            Assert.True(preview.Value!.Png.Length > 1000);
            using var image = PdfSharp.Drawing.XImage.FromStream(new MemoryStream(preview.Value.Png));
            Assert.Equal(1600, image.PixelHeight);
            Assert.Equal(1, preview.Value.PageCount);
        }
    }

    [Fact]
    public async Task MakingStartupPrivatePreservesPaidPromotionTimeUntilRepublished()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var startup = await h.Db(db => db.Startups.SingleAsync(s => s.Id == founder.StartupId));
        var campaign = await h.Db(db => db.Promotions.SingleAsync(p => p.StartupId == founder.StartupId));
        var originalSeconds = campaign.RemainingSeconds;
        var profile = new RiseUp.Facade.Startups.UpdateStartupRequest(startup.Name, startup.Tagline, startup.Description, startup.Industry, startup.Stage,
            startup.Location, startup.FoundingYear, startup.BusinessModel, null, startup.Tags, startup.FundingGoalBdt,
            "Bangladesh", "Dhaka", ProductStage.Mvp, PublicationStatus.Draft);
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        var hidden = await h.Run<RiseUp.Facade.Startups.IStartupFacade, Result>(f => f.UpdateProfileAsync(founder, profile));
        Assert.True(hidden.IsSuccess, hidden.Error.Message);
        var paused = await h.Db(db => db.Promotions.SingleAsync(p => p.Id == campaign.Id));
        Assert.Equal(PromotionStatus.Paused, paused.Status);
        Assert.Equal(originalSeconds - 60, paused.RemainingSeconds);
        h.Clock.Advance(TimeSpan.FromHours(1));
        var published = await h.Run<RiseUp.Facade.Startups.IStartupFacade, Result>(f => f.UpdateProfileAsync(founder, profile with { PublicationStatus = PublicationStatus.Published }));
        Assert.True(published.IsSuccess, published.Error.Message);
        var resumed = await h.Db(db => db.Promotions.SingleAsync(p => p.Id == campaign.Id));
        Assert.Equal(PromotionStatus.Active, resumed.Status);
        Assert.Equal(paused.RemainingSeconds, resumed.RemainingSeconds);
        Assert.Equal(h.Clock.UtcNow, resumed.LastTickUtc);
    }

    [Fact]
    public async Task SandboxRejectsSpacedFinancialClaimsWithActionableFeedback()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var investor = await h.Imran();
        var result = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value, "We offer g u a r a n t e e d returns. Contact us on whats app.", Guid.NewGuid().ToString())));
        Assert.Equal(ErrorCodes.ContentRejected, result.Error.Code);
        Assert.Contains("Remove promises", result.Error.Message);
        Assert.DoesNotContain("misleading_financial_claim", result.Error.Message);
    }
}
