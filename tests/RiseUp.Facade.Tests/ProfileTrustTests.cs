using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Facade.Discovery;
using RiseUp.Facade.Investors;
using RiseUp.Facade.Profiles;
using RiseUp.Facade.Startups;
using RiseUp.Facade.TeamAccounts;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Tests;

public sealed class ProfileTrustTests
{
    [Fact]
    public async Task RequiredChecklistExcludesOptionalDocumentsAndCountsRenewalForExactlyFourteenDays()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var admin = await h.Admin("verify");
        var sid = founder.StartupId!.Value;
        Task<T> Run<T>(Func<IProfileEvidenceFacade, Task<T>> call) => h.Run(call);
        Task<BusinessVerification?> Status() => Run(f => f.BusinessStatusAsync(sid, default));
        Assert.Null(await Status());
        await h.Db(async db => { (await db.Startups.FindAsync(sid))!.LegalStructure = LegalStructure.SoleProprietorship; return await db.SaveChangesAsync(); });
        Assert.Null((await Status())!.Percentage);
        Assert.True((await Run(f => f.AddRequirementAsync(founder, sid, "Registration", default))).IsFailure);
        Assert.True((await Run(f => f.EnsureChecklistAsync(founder, sid, default))).IsSuccess);
        Assert.True((await Run(async f => await f.ConfirmChecklistAsync(admin, sid, "Reviewed Bangladesh scope, tax, authority and sector applicability", await h.ChecklistScope(sid), default))).IsSuccess);
        var rows = await Run(f => f.ListAsync(founder, default));
        var expiring = rows.Single(e => e.DocumentType == BusinessDocumentType.TradeLicence);
        var perpetual = rows.Single(e => e.DocumentType == BusinessDocumentType.TaxRegistration);
        foreach (var row in rows)
            Assert.True((await Run(f => f.SubmitAsync(founder, row.Id, row.Label, "https://registry.example/record", null, default))).IsSuccess);
        var expiryDate = DhakaTime.ToDhakaDate(h.Clock.UtcNow);
        Assert.True((await Run(f => f.ReviewAsync(admin, expiring.Id, true, true, expiryDate, "Matched official registry", default, new(true, "Official registry checked")))).IsSuccess);
        Assert.Equal(50m, (await Status())!.Percentage);
        Assert.True((await Run(f => f.SubmitAsync(founder, null, "Optional award", "https://awards.example/winner", null, default))).IsSuccess);
        var optional = (await Run(f => f.ListAsync(founder, default))).Single(e => e.Label == "Optional award");
        Assert.True((await Run(f => f.ReviewAsync(admin, optional.Id, true, false, null, "Matched award listing", default, new(true, "Official award listing")))).IsSuccess);
        Assert.Equal(50m, (await Status())!.Percentage);
        Assert.True((await Run(f => f.ReviewAsync(admin, perpetual.Id, true, true, null, "Matched tax certificate", default, new(true, "Official tax record checked")))).IsSuccess);
        Assert.Equal(100m, (await Status())!.Percentage);
        var expiry = DhakaTime.FromDhaka(expiryDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
        h.Clock.UtcNow = expiry.AddDays(14).AddTicks(-1);
        Assert.Equal(1, (await Status())!.InGrace);
        Assert.Equal(100m, (await Status())!.Percentage);
        Assert.True((await Run(f => f.SubmitAsync(founder, expiring.Id, expiring.Label, "https://registry.example/renewal", null, default))).IsSuccess);
        Assert.Equal(100m, (await Status())!.Percentage);
        Assert.True((await Run(f => f.ReviewAsync(admin, expiring.Id, false, true, null, "Renewal is incomplete", default))).IsSuccess);
        Assert.Equal(100m, (await Status())!.Percentage);
        h.Clock.UtcNow = expiry.AddDays(14);
        Assert.Equal(50m, (await Status())!.Percentage);
        Assert.True((await Run(f => f.ReviewAsync(admin, expiring.Id, true, true, DhakaTime.ToDhakaDate(h.Clock.UtcNow.AddYears(1)), "Renewal now confirmed", default, new(true, "Current licence record checked")))).IsSuccess);
        Assert.Equal(100m, (await Status())!.Percentage);
    }

    [Fact]
    public async Task InvestorPreferencesPledgeAndAffiliationHaveIndependentGates()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Investor();
        var admin = await h.Admin("verify");
        await h.Db(async db => { var i = (await db.InvestorProfiles.FindAsync(investor.InvestorId))!; i.NoFeePledgeAcceptedAtUtc = null; i.InvestorType = ""; i.PreferredIndustries = ""; i.PreferredStages = ""; return await db.SaveChangesAsync(); });
        Task<Result> Toggle() => h.Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(investor, true));
        Assert.True((await Toggle()).IsFailure);
        Assert.True((await h.Run<IInvestorFacade, Result>(f => f.UpdatePreferencesAsync(investor,
            new("Interested in early ideas", "", [], null, null, "Angel investor", true, true, true), default))).IsSuccess);
        Assert.True((await Toggle()).IsSuccess);
        Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f => f.SubmitAsync(investor, null, "Partner at Example Ventures", "https://example.org/team", null, default))).IsSuccess);
        async Task<InvestorDetailDto> Public() => (await h.Run<IInvestorFacade, Result<InvestorDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, investor.InvestorId!.Value))).Value!;
        Assert.Equal("", (await Public()).Card.Affiliation);
        var record = Assert.Single(await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(f => f.ListAsync(investor, default)));
        Assert.Empty(await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(f => f.ListAsync(Actor.Anonymous, default)));
        Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f => f.ReviewAsync(admin, record.Id, true, false, null, "Matched official team listing", default, version: record.Version))).IsSuccess);
        Assert.Equal("Partner at Example Ventures", (await Public()).Card.Affiliation);
        Assert.Null((await Public()).Card.Headline);
        var match = MatchingFacade.ToProfile(await h.Db(db => db.InvestorProfiles.SingleAsync(i => i.Id == investor.InvestorId)), true);
        Assert.Equal(70, RuleBasedMatcher.Score(match with { Location = "" }, new(100, ["Unusual industry"], [FundingStage.Seed], null, null, "", "")).Score);
    }

    [Fact]
    public async Task OnlyLatestAffiliationCanBeReviewedAndInvitationsRemainIndependentOfIntake()
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Imran(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        async Task<ProfileEvidence> Submit(string path, int? id = null)
        {
            var result = await h.Run<IProfileEvidenceFacade, Result>(f => f.SubmitAsync(investor, id, "Partner at Demo Ventures",
                "https://example.org/" + path, null, default));
            Assert.True(result.IsSuccess, result.Error.Message);
            return Assert.Single(await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(f => f.ListAsync(investor, default)));
        }
        Task<Result> Approve(ProfileEvidence row) => h.Run<IProfileEvidenceFacade, Result>(f =>
            f.ReviewAsync(admin, row.Id, true, false, null, "Reviewed team directory", default, version: row.Version));
        Task<Result<int>> Invite() => h.Run<IConnectionRequestFacade, Result<int>>(f =>
            f.SendInvitationAsync(investor, founder.StartupId!.Value, "Review our thesis", Guid.NewGuid().ToString()));
        Task<int> Used() => h.Run<IConnectionRequestFacade, int>(f => f.InvitationsUsedTodayAsync(investor.InvestorId!.Value));
        var first = await Submit("original");
        var second = await Submit("new");
        var current = await Submit("correction", second.Id);
        Assert.Equal(ErrorCodes.Conflict, (await Approve(first)).Error.Code);
        Assert.Equal(ErrorCodes.Conflict, (await Approve(second)).Error.Code);
        var used = await Used();
        Assert.Equal(ErrorCodes.NotVerified, (await Invite()).Error.Code);
        Assert.Equal(used, await Used());
        Assert.True((await Approve(current)).IsSuccess);
        Assert.True((await Approve(current)).IsFailure);
        Assert.True((await h.Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(investor, false))).IsSuccess);
        var invitation = await Invite();
        Assert.True(invitation.IsSuccess, invitation.Error.Message);
        Assert.Equal(used + 1, await Used());
        async Task<bool> Ready() => (await h.Run<IConnectionRequestFacade, IReadOnlyList<RequestDto>>(f =>
            f.ListForActorAsync(founder))).Single(r => r.Id == invitation.Value).InvestorReady;
        var pending = await Submit("updated");
        Assert.False(await Ready());
        Task<Result> Accept() => h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(founder, invitation.Value, true, null));
        Assert.Equal(ErrorCodes.NotVerified, (await Accept()).Error.Code);
        Assert.True((await Approve(pending)).IsSuccess);
        Assert.True(await Ready());
        Assert.True((await Accept()).IsSuccess);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AffiliationExpiresAtDhakaMidnightWithoutChargingOrConnecting(bool alreadySent)
    {
        await using var h = await TestHost.CreateAsync();
        var investor = await h.Imran(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        int id = investor.InvestorId!.Value;
        const string label = "Partner at Demo Ventures";
        Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f =>
            f.SubmitAsync(investor, null, label, "https://example.org/team", null, default))).IsSuccess);
        var row = Assert.Single(await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(f => f.ListAsync(investor, default)));
        var today = DhakaTime.ToDhakaDate(h.Clock.UtcNow);
        Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f =>
            f.ReviewAsync(admin, row.Id, true, false, today, "Matched public directory", default, version: row.Version))).IsSuccess);
        Task<Result> Enable() => h.Run<IInvestorFacade, Result>(f => f.SetReceivePitchesAsync(investor, true));
        async Task<InvestorDetailDto> Public() => (await h.Run<IInvestorFacade, Result<InvestorDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, id))).Value!;
        Task<bool> Listed() => h.Run<IInvestorRepository, bool>(async r => (await r.SearchActiveVerifiedAsync(label, 10, default)).Any(i => i.Id == id));
        Task<Result<int>> Pitch() => h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder,
            new(id, "Nodi Freight connects SME shippers with vetted carriers across 38 districts.", Guid.NewGuid().ToString())));
        Task<int> Credits() => h.Db(db => db.Wallets.Where(w => w.StartupId == founder.StartupId).SumAsync(w => w.WelcomeBalance + w.PurchasedBalance));
        Assert.True((await Enable()).IsSuccess);
        var request = alreadySent ? await Pitch() : null;
        if (alreadySent) Assert.True(request!.IsSuccess, request.Error.Message);
        var before = await Credits();
        h.Clock.UtcNow = DhakaTime.FromDhaka(today.AddDays(1).ToDateTime(TimeOnly.MinValue)).AddTicks(-1);
        Assert.Equal(label, (await Public()).Card.Affiliation);
        Assert.True(await Listed());
        h.Clock.Advance(TimeSpan.FromTicks(1));
        var card = (await Public()).Card;
        Assert.Empty(card.Affiliation);
        Assert.False(card.ReceivePitches);
        Assert.False(await Listed());
        Assert.True((await Enable()).IsFailure);
        if (alreadySent)
        {
            var decision = await h.Run<IConnectionRequestFacade, Result>(f => f.RespondAsync(investor, request!.Value, true, null));
            Assert.Equal(ErrorCodes.NotVerified, decision.Error.Code);
            Assert.Null(await h.Run<IConnectionRequestFacade, int?>(f => f.ConversationForRequestAsync(investor, request!.Value)));
        }
        else Assert.Equal(ErrorCodes.PitchDisabled, (await Pitch()).Error.Code);
        Assert.Equal(before, await Credits());
    }

    [Fact]
    public async Task CofounderNeedsPersonalConsentAndManualIdentityApproval()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var team = await h.Team();
        var admin = await h.Admin("verify");
        await h.Db(async db => { (await db.TeamAccounts.FindAsync(team.TeamAccountId))!.IsCofounder = true; return await db.SaveChangesAsync(); });
        Task<Result> Consent(bool approve) => h.Run<ITeamAccountFacade, Result>(f => f.ApproveListingAsync(team, approve, default));
        async Task<bool> Listed() => (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, founder.StartupId!.Value, "guest"))).Value!.Team!.Any(t => t.Name == team.Name);
        Assert.False(await Listed());
        Assert.True((await Consent(true)).IsSuccess);
        Assert.False(await Listed());
        foreach (var label in new[] { "NID", "Selfie" })
        {
            var file = await h.UploadAsync([0xff, 0xd8, 0xff, 0xd9], label + ".jpg", "image/jpeg");
            Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f => f.SubmitAsync(team, null, label, null, file, default))).IsSuccess);
            var record = (await h.Run<IProfileEvidenceFacade, IReadOnlyList<ProfileEvidence>>(f => f.ListAsync(team, default))).Single(e => e.Label == label);
            Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f => f.ReviewAsync(admin, record.Id, true, false, null, "Matched identity and selfie", default))).IsFailure);
            var opened = await h.Run<IProfileEvidenceFacade, Result<Stream>>(f => f.OpenAsync(admin, record.Id, default));
            Assert.True(opened.IsSuccess);
            opened.Value!.Dispose();
            Assert.True((await h.Run<IProfileEvidenceFacade, Result>(f => f.ReviewAsync(admin, record.Id, true, false, null, "Matched identity and selfie", default))).IsSuccess);
        }
        Assert.True(await Listed());
        Assert.True((await Consent(false)).IsSuccess);
        Assert.False(await Listed());
        foreach (var role in new[] { "Advisor", "Mentor", "Co-founder" })
            Assert.True((await h.Run<ITeamAccountFacade, Result<OneTimeCredential>>(f => f.CreateAsync(founder, new("Sample Member", role, "new.member", "member@example.org", null)))).IsFailure);
    }

    [Theory]
    [InlineData(DocumentKind.Financial)]
    [InlineData(DocumentKind.Legal)]
    public async Task SensitivePdfsRequireGrantAndCurrentNdaAndWatermarkEveryOpen(DocumentKind kind)
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Investor();
        var other = await h.Imran();
        using var pdf = new PdfDocument();
        pdf.AddPage(); pdf.AddPage();
        using var original = new MemoryStream();
        pdf.Save(original, false);
        var originalBytes = original.ToArray();
        var upload = await h.UploadAsync(originalBytes, "private.pdf", "application/pdf");
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> action) => h.Run(action);
        Assert.True((await Run(f => f.RegisterUploadAsync(founder, "private.pptx", kind, 10, upload.StorageKey))).IsFailure);
        var id = (await Run(f => f.RegisterUploadAsync(founder, upload.FileName, kind, upload.SizeBytes, upload.StorageKey))).Value;
        await Run(f => f.ProcessScanQueueAsync());
        Assert.True((await Run(f => f.OpenAsync(investor, id, default))).IsFailure);
        Assert.True((await Run(f => f.GrantAsync(founder, id, investor.InvestorId!.Value))).IsSuccess);
        Assert.Equal("nda_required", (await Run(f => f.OpenAsync(investor, id, default))).Error.Code);
        Assert.True((await Run(f => f.AcceptNdaAsync(other, id, NdaAgreement.Version, default))).IsFailure);
        Assert.True((await Run(f => f.AcceptNdaAsync(investor, id, "outdated", default))).IsFailure);
        Assert.True((await Run(f => f.AcceptNdaAsync(investor, id, NdaAgreement.Version, default))).IsSuccess);
        for (var n = 0; n < 2; n++)
        {
            var result = await Run(f => f.OpenAsync(investor, id, default));
            Assert.True(result.IsSuccess, result.Error.Message);
            using var content = result.Value.Content;
            using var output = new MemoryStream();
            await content.CopyToAsync(output);
            Assert.NotEqual(originalBytes, output.ToArray());
            output.Position = 0;
            using var stamped = PdfReader.Open(output, PdfDocumentOpenMode.Import);
            Assert.Equal(2, stamped.PageCount);
            Assert.All(stamped.Pages.Cast<PdfPage>(), page => Assert.True(page.Contents.Elements.Count > 0));
        }
        using var source = await h.Services.GetRequiredService<IFileStorage>().OpenAsync(upload.StorageKey);
        using var saved = new MemoryStream();
        await source!.CopyToAsync(saved);
        Assert.Equal(originalBytes, saved.ToArray());
        Assert.True((await Run(f => f.RevokeAsync(founder, id, investor.InvestorId!.Value))).IsSuccess);
        Assert.True((await Run(f => f.OpenAsync(investor, id, default))).IsFailure);
    }

    [Fact]
    public async Task PublicationAndPublicTractionAreIndependentOfRegistrationAndIdentity()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.PendingFounder();
        var request = new UpdateStartupRequest("An idea", "Helping local shops", "A new idea for inventory", "Retail", FundingStage.PreSeed,
            "", 0, null, null, null, 0, "Bangladesh", "Dhaka", ProductStage.Idea, PublicationStatus.Published);
        Task<Result> Save(UpdateStartupRequest value) => h.Run<IStartupFacade, Result>(f => f.UpdateProfileAsync(founder, value));
        Assert.True((await Save(request with { City = "" })).IsFailure);
        Assert.True((await Save(request)).IsSuccess);
        Assert.True((await h.Run<IStartupFacade, Result>(f => f.SaveMetricAsync(founder, null, "Monthly users", "120", new DateOnly(2026, 10, 1), false, default))).IsSuccess);
        var view = (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, founder.StartupId!.Value, "guest"))).Value!;
        Assert.Equal(VerificationStatus.Pending, view.Status);
        Assert.Null(view.BusinessVerification);
        Assert.Contains(view.PublicMetrics!, m => m.Name == "Monthly users" && m.Period == new DateOnly(2026, 10, 1));
        Assert.Null(view.ContactEmail);
        Assert.True((await Save(request with { PublicationStatus = PublicationStatus.Hidden })).IsSuccess);
        Assert.True((await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(Actor.Anonymous, founder.StartupId!.Value, "guest"))).IsFailure);
    }

    [Fact]
    public async Task AcceptedConnectionSharesEmailAndPhoneCanBeHidden()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder();
        var investor = await h.Investor();
        Assert.True((await h.Run<IProfileFacade, Result>(f => f.SetPhoneSharingAsync(founder, false, default))).IsSuccess);
        var view = (await h.Run<IStartupFacade, Result<StartupDetailDto>>(f => f.GetDetailAsync(investor, founder.StartupId!.Value, "investor"))).Value!;
        Assert.NotEmpty(view.ContactEmail!);
        Assert.Null(view.ContactPhone);
        Assert.Equal("Founder", view.OwnerName);
    }
}
