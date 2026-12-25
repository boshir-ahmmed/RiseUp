using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;
using RiseUp.Facade.Common;
using RiseUp.Facade.ConnectionRequests;
using RiseUp.Facade.Startups;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Results;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Tests;

public class BusinessChecklistTests
{
    private const string Scope = "Reviewed jurisdiction, tax/VAT, representation, local presence and sector licence applicability.";
    private static readonly BusinessReviewInput Match = new(true, "Official registry matched the current legal entity; manual review.");
    private static Task<T> Run<T>(TestHost h, Func<IProfileEvidenceFacade, Task<T>> call) => h.Run(call);
    private static async Task<IReadOnlyList<ProfileEvidence>> Prepare(TestHost h, Actor founder, LegalStructure structure)
    {
        await h.Db(async db => { (await db.Startups.FindAsync(founder.StartupId))!.LegalStructure = structure; return await db.SaveChangesAsync(); });
        return await Run(h, f => f.ListAsync(founder, default));
    }
    private static async Task Approve(TestHost h, Actor founder, Actor admin, ProfileEvidence item)
    {
        Assert.True((await Run(h, f => f.SubmitAsync(founder, item.Id, item.Label, "https://registry.example/private-reference", null, default))).IsSuccess);
        var expires = item.DocumentType == BusinessDocumentType.TradeLicence ? DhakaTime.ToDhakaDate(h.Clock.UtcNow.AddYears(1)) : (DateOnly?)null;
        var result = await Run(h, f => f.ReviewAsync(admin, item.Id, true, item.Required, expires, "Official evidence reviewed", default, Match));
        Assert.True(result.IsSuccess, result.Error.Message);
    }

    [Theory]
    [InlineData(LegalStructure.SoleProprietorship, 2)]
    [InlineData(LegalStructure.Partnership, 3)]
    [InlineData(LegalStructure.PrivateLimited, 5)]
    [InlineData(LegalStructure.OnePersonCompany, 4)]
    [InlineData(LegalStructure.PublicLimited, 5)]
    [InlineData(LegalStructure.ForeignEntity, 2)]
    public async Task EveryStructureRequiresTheWholeBaselineAndManualScopeConfirmation(LegalStructure structure, int required)
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        var rows = await Prepare(h, founder, structure);
        Assert.Equal(required, rows.Count);
        Assert.Equal(required, (await Run(h, f => f.ListAsync(founder, default))).Count); // repeat-safe
        var initial = await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default));
        Assert.Null(initial!.Percentage);
        Assert.False(initial.Complete);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        Assert.Equal(0m, (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Percentage);
        await Approve(h, founder, admin, rows[0]);
        Assert.Equal(decimal.Round(100m / required, 2, MidpointRounding.ToZero), (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Percentage);
        foreach (var row in rows.Skip(1)) await Approve(h, founder, admin, row);
        var complete = (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!;
        Assert.Equal(100m, complete.Percentage); Assert.True(complete.Complete);
        Assert.All(complete.Documents!, d => Assert.Equal("Approved", d.Status));
    }

    [Fact]
    public async Task LegacyOneOfOneApprovalCannotProduceOneHundredPercent()
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        await h.Db(async db => {
            (await db.Startups.FindAsync(founder.StartupId))!.LegalStructure = LegalStructure.PrivateLimited;
            db.Set<ProfileEvidence>().Add(new() { AccountId = founder.AccountId, StartupId = founder.StartupId, LegalStructure = LegalStructure.PrivateLimited,
                Label = "Old registration", Required = true, Approved = true, ReferenceUrl = "https://registry.example/old", ApprovedReferenceUrl = "https://registry.example/old" });
            return await db.SaveChangesAsync();
        });
        var status = (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!;
        Assert.Equal(6, status.Required); Assert.Equal(0, status.Approved); Assert.Null(status.Percentage);
        var legacy = await h.ChecklistScope(founder.StartupId!.Value);
        Assert.True((await Run(h, f => f.ConfirmChecklistAsync(admin, founder.StartupId.Value, Scope, legacy, default))).IsFailure);
        Assert.Null((await Run(h, f => f.BusinessStatusAsync(founder.StartupId.Value, default)))!.Percentage);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        Assert.Equal(0m, (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Percentage);
    }

    [Fact]
    public async Task ReviewCannotRemoveRequirementsOrSkipLegalNameAndSourceChecks()
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        var item = (await Prepare(h, founder, LegalStructure.SoleProprietorship)).Single(e => e.DocumentType == BusinessDocumentType.TaxRegistration);
        Assert.True((await Run(h, f => f.SubmitAsync(founder, item.Id, item.Label, "https://registry.example/tax", null, default))).IsSuccess);
        foreach (var input in new BusinessReviewInput?[] { null, new(false, "Official source checked"), new(true, "") })
            Assert.True((await Run(h, f => f.ReviewAsync(admin, item.Id, true, true, null, "Checked details", default, input))).IsFailure);
        Assert.True((await Run(h, f => f.ReviewAsync(admin, item.Id, true, false, null, "Checked details", default, Match))).IsFailure);
        var self = admin with { AccountId = founder.AccountId };
        Assert.True((await Run(h, f => f.ReviewAsync(self, item.Id, true, true, null, "Checked details", default, Match))).IsFailure);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(self, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsFailure);
        Assert.True((await Run(h, f => f.RetireRequirementAsync(admin, item.Id, Scope, default))).IsFailure);
    }

    [Fact]
    public async Task AdditionalRequirementsAndRetirementRequireFreshScopeConfirmation()
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        await Prepare(h, founder, LegalStructure.SoleProprietorship);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        Assert.True((await Run(h, f => f.AddRequirementAsync(admin, founder.StartupId!.Value, "Activity-specific licence", default))).IsSuccess);
        Assert.Null((await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Percentage);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        var custom = (await Run(h, f => f.ListAsync(founder, default))).Single(e => e.DocumentType == BusinessDocumentType.Other);
        Assert.True((await Run(h, f => f.RetireRequirementAsync(admin, custom.Id, "The reviewed activity does not require this licence; official source checked.", default))).IsSuccess);
        Assert.Null((await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Percentage);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        Assert.Equal(2, (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!.Required);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("structure")]
    [InlineData("country")]
    public async Task LegalIdentityChangesInvalidateBusinessApprovalsButNotFounderIdentity(string change)
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        var rows = await Prepare(h, founder, LegalStructure.SoleProprietorship);
        foreach (var row in rows) await Approve(h, founder, admin, row);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, founder.StartupId!.Value, Scope, await h.ChecklistScope(founder.StartupId!.Value), default))).IsSuccess);
        var startup = await h.Db(db => db.Startups.SingleAsync(s => s.Id == founder.StartupId));
        var identityUntil = startup.VerifiedUntilUtc;
        var input = new UpdateStartupRequest(change == "name" ? "Renamed Legal Business" : startup.Name, startup.Tagline, startup.Description,
            startup.Industry, startup.Stage, startup.Location, startup.FoundingYear, startup.BusinessModel, null, startup.Tags, startup.FundingGoalBdt,
            change == "country" ? "Singapore" : startup.Country, startup.City, ProductStage.Mvp, PublicationStatus.Published, false,
            change == "structure" ? LegalStructure.PrivateLimited : LegalStructure.SoleProprietorship);
        var edited = await h.Run<IStartupFacade, Result>(f => f.UpdateProfileAsync(founder, input));
        Assert.True(edited.IsSuccess, edited.Error.Message);
        var after = (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!;
        Assert.Null(after.Percentage); Assert.Equal(0, after.Approved);
        Assert.Equal(identityUntil, await h.Db(db => db.Startups.Where(s => s.Id == founder.StartupId).Select(s => s.VerifiedUntilUtc).SingleAsync()));
        var investor = await h.Imran();
        var pitch = await h.Run<IConnectionRequestFacade, Result<int>>(f => f.SendPitchAsync(founder, new(investor.InvestorId!.Value,
            "We build freight software for shippers in Bangladesh and seek investment to improve operations.", Guid.NewGuid().ToString())));
        Assert.True(pitch.IsSuccess, pitch.Error.Message);
    }
    [Fact]
    public async Task OwnershipChangeRemovesFormerOwnerAccessAndRequiresFreshEvidenceReview()
    {
        await using var h = await TestHost.CreateAsync(); var oldOwner = await h.Founder(); var admin = await h.Admin("verify");
        var rows = await Prepare(h, oldOwner, LegalStructure.SoleProprietorship);
        foreach (var row in rows) await Approve(h, oldOwner, admin, row);
        await Run(h, async f => await f.ConfirmChecklistAsync(admin, oldOwner.StartupId!.Value, Scope, await h.ChecklistScope(oldOwner.StartupId!.Value), default));
        var recipient = await h.Imran();
        await h.Db(async db => { (await db.Startups.FindAsync(oldOwner.StartupId))!.OwnerAccountId = recipient.AccountId!.Value; return await db.SaveChangesAsync(); });
        var newOwner = recipient with { Role = PrimaryRole.Founder, StartupId = oldOwner.StartupId, InvestorId = null };
        Assert.Empty(await Run(h, f => f.ListAsync(oldOwner, default)));
        var transferred = await Run(h, f => f.ListAsync(newOwner, default));
        Assert.Equal(rows.Count, transferred.Count);
        var status = (await Run(h, f => f.BusinessStatusAsync(oldOwner.StartupId!.Value, default)))!;
        Assert.Null(status.Percentage); Assert.Equal(0, status.Approved);
        Assert.True((await Run(h, f => f.SubmitAsync(oldOwner, rows[0].Id, rows[0].Label, "https://registry.example/old-owner", null, default))).IsFailure);
        foreach (var row in transferred) await Approve(h, newOwner, admin, row);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, newOwner.StartupId!.Value, Scope, await h.ChecklistScope(newOwner.StartupId!.Value), default))).IsSuccess);
        Assert.Equal(100m, (await Run(h, f => f.BusinessStatusAsync(newOwner.StartupId!.Value, default)))!.Percentage);
    }

    [Fact]
    public async Task PublicStatusContainsResultsButNoPrivateReferencesOrReviewNotes()
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder(); var admin = await h.Admin("verify");
        var rows = await Prepare(h, founder, LegalStructure.SoleProprietorship);
        await Approve(h, founder, admin, rows[0]);
        var status = await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default));
        var json = System.Text.Json.JsonSerializer.Serialize(status);
        Assert.DoesNotContain("registry.example", json);
        Assert.DoesNotContain("Official evidence reviewed", json);
        Assert.DoesNotContain("manual review", json);
        Assert.DoesNotContain("StorageKey", json);
    }

    [Fact]
    public async Task LegacySqliteUpgradePreservesEvidenceWithoutInventingApprovals()
    {
        await using var h = await TestHost.CreateAsync(); var founder = await h.Founder();
        var id = await h.Db(async db => {
            (await db.Startups.FindAsync(founder.StartupId))!.LegalStructure = LegalStructure.SoleProprietorship;
            var old = new ProfileEvidence { AccountId = founder.AccountId, StartupId = founder.StartupId, LegalStructure = LegalStructure.SoleProprietorship,
                Label = "Legacy document", Required = true, Approved = true, FileName = "retained.pdf", ReferenceUrl = "https://registry.example/retained" };
            db.Set<ProfileEvidence>().Add(old); await db.SaveChangesAsync(); return old.Id;
        });
        await h.Db(async db => {
            await db.Database.ExecuteSqlRawAsync("""
                DROP INDEX IX_ProfileEvidence_StartupId_LegalStructure_DocumentType;
                ALTER TABLE ProfileEvidence DROP COLUMN DocumentType;
                ALTER TABLE ProfileEvidence DROP COLUMN ApprovedLegalName;
                ALTER TABLE ProfileEvidence DROP COLUMN ApprovedAtUtc;
                ALTER TABLE ProfileEvidence DROP COLUMN ReviewedAtUtc;
                ALTER TABLE ProfileEvidence DROP COLUMN RegistrySource;
                ALTER TABLE ProfileEvidence DROP COLUMN DraftDetails;
                ALTER TABLE ProfileEvidence DROP COLUMN SubmittedDetails;
                ALTER TABLE ProfileEvidence DROP COLUMN ApprovedDetails;
                ALTER TABLE ProfileEvidence DROP COLUMN SubmittedAtUtc;
                ALTER TABLE ProfileEvidence DROP COLUMN Decision;
                ALTER TABLE Startups DROP COLUMN BusinessChecklistFingerprint;
                ALTER TABLE Startups DROP COLUMN BusinessChecklistConfirmedAtUtc;
                ALTER TABLE Startups DROP COLUMN BusinessChecklistConfirmedByAccountId;
                """);
            await db.InitializeDemoDatabaseAsync();
            await db.InitializeDemoDatabaseAsync();
            return 0;
        });
        var preserved = await h.Db(db => db.Set<ProfileEvidence>().SingleAsync(e => e.Id == id));
        Assert.Equal("retained.pdf", preserved.FileName);
        Assert.Equal("https://registry.example/retained", preserved.ReferenceUrl);
        Assert.Null(preserved.ApprovedAtUtc); Assert.Null(preserved.ApprovedLegalName);
        Assert.Equal(BusinessDocumentType.Other, preserved.DocumentType);
        var status = (await Run(h, f => f.BusinessStatusAsync(founder.StartupId!.Value, default)))!;
        Assert.Null(status.Percentage); Assert.Equal(0, status.Approved);
    }

}
