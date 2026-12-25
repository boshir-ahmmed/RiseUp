using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Abstractions;
using RiseUp.Facade.Verification;
using RiseUp.Framework.Time;

namespace RiseUp.Facade.Tests;

public class BusinessFormTests
{
    private static Task<T> Run<T>(TestHost h, Func<IProfileEvidenceFacade, Task<T>> call) => h.Run(call);
    private static Dictionary<string, string> Fields(BusinessDocumentType type) =>
        BusinessForms.Get(type).Fields.ToDictionary(f => f.Key, f => f.Key switch
        {
            "date" => "2026-01-01", "expiry" => "2026-11-08", "share" => "31.5",
            "tin" => "123456789012", "bin" => "123456789-1234", _ => "Private detail"
        });
    private static BusinessReview Approval(Guid version, BusinessDocumentType type) =>
        new(version, BusinessDecision.Approved, "Private outcome", "Private source", true,
            Fields(type).Keys.ToArray(), type == BusinessDocumentType.TradeLicence ? new(2026, 11, 8) : null);

    [Fact]
    public async Task SixChecksWithVatAreScopedAndPrivateAndExpireAtDhakaMidnight()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var admin = await h.Admin("verify"); var investor = await h.Investor();
        var sid = founder.StartupId!.Value;
        await h.Db(async db => { (await db.Startups.FindAsync(sid))!.LegalStructure = LegalStructure.PrivateLimited; return await db.SaveChangesAsync(); });
        var first = (await Run(h, f => f.ListAsync(founder, default))).First();
        var original = await Run(h, f => f.BusinessCaseAsync(admin, first.Id, default));
        Assert.True((await Run(h, f => f.RequireVatAsync(founder, sid, default))).IsSuccess);
        var stale = await Run(h, f => f.ConfirmChecklistAsync(admin, sid, "Reviewed jurisdiction and permits", original!.ScopeFingerprint, default));
        Assert.Equal(Framework.Results.ErrorCodes.Conflict, stale.Error.Code);
        Assert.False((await Run(h, f => f.BusinessStatusAsync(sid, default)))!.ChecklistConfirmed);
        Assert.True((await Run(h, f => f.RequireVatAsync(founder, sid, default))).IsFailure);
        var rows = await Run(h, f => f.ListAsync(founder, default));
        Assert.Equal(6, rows.Count);
        foreach (var row in rows)
        {
            var id = row.Id;
            var entry = new BusinessEntry(row.Version, Fields(row.DocumentType), false);
            Assert.Null(await Run(h, f => f.BusinessCaseAsync(investor, id, default)));
            Assert.Null(await Run(h, f => f.BusinessCaseAsync(admin with { MfaSatisfied = false }, id, default)));
            Assert.True((await Run(h, f => f.SaveBusinessAsync(founder with { AccountId = investor.AccountId }, id, entry, default))).IsFailure);
            Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry, default))).IsSuccess);
            Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry, default))).IsFailure);
            var submitted = (await Run(h, f => f.BusinessCaseAsync(admin, id, default)))!.Item;
            Assert.DoesNotContain("Private detail", submitted.SubmittedDetails);
            var approve = Approval(submitted.Version, row.DocumentType);
            Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve with { Matches = [] }, default))).IsFailure);
            Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve with { Source = null }, default))).IsFailure);
            Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve, default))).IsSuccess);
            Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve, default))).IsFailure);
        }
        Task<BusinessVerification?> Status() => Run(h, f => f.BusinessStatusAsync(sid, default));
        Assert.False((await Status())!.Complete);
        Assert.True((await Run(h, async f => await f.ConfirmChecklistAsync(admin, sid, "Reviewed jurisdiction, VAT and permits", await h.ChecklistScope(sid), default))).IsSuccess);
        var status = (await Status())!;
        Assert.True(status.Complete);
        Assert.Equal(100m, status.Percentage);
        Assert.DoesNotContain("Private", JsonSerializer.Serialize(status));
        h.Clock.UtcNow = DhakaTime.FromDhaka(new DateTime(2026, 11, 9)).AddTicks(-1);
        Assert.True((await Status())!.Complete);
        h.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal("Renewal needed", (await Status())!.Status);
        Assert.Equal(5, (await Status())!.Approved);
        Assert.False((await Status())!.Complete);
    }

    [Fact]
    public async Task DraftCorrectionProofAndPreviewCannotBeBypassed()
    {
        await using var h = await TestHost.CreateAsync();
        var founder = await h.Founder(); var admin = await h.Admin("verify");
        await h.Db(async db => { (await db.Startups.FindAsync(founder.StartupId))!.LegalStructure = LegalStructure.SoleProprietorship; return await db.SaveChangesAsync(); });
        var row = (await Run(h, f => f.ListAsync(founder, default))).Single(e => e.DocumentType == BusinessDocumentType.TaxRegistration);
        var id = row.Id;
        async Task<Guid> Version() => (await Run(h, f => f.BusinessCaseAsync(founder, id, default)))!.Item.Version;
        var entry = new BusinessEntry(row.Version, new() { ["tin"] = "123" }, true);
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry with { Draft = false }, default))).IsFailure);
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry, default))).IsSuccess);
        Assert.Null((await Run(h, f => f.BusinessCaseAsync(admin, id, default)))!.Item.DraftDetails);
        Assert.NotNull((await Run(h, f => f.BusinessCaseAsync(founder, id, default)))!.Item.DraftDetails);
        entry = new(await Version(), Fields(row.DocumentType), false);
        var file = await h.UploadAsync(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="), "proof.png", "image/png");
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry with { File = file }, default))).IsFailure);
        foreach (var decision in new[] { BusinessDecision.Changes, BusinessDecision.Declined, BusinessDecision.Proof })
        {
            Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry, default))).IsSuccess);
            var request = new BusinessReview(await Version(), decision, "Please review tax registration.", null, false, []);
            Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, request, default))).IsSuccess);
            entry = entry with { Version = await Version() };
        }
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry, default))).IsFailure);
        Assert.True((await Run(h, f => f.SubmitAsync(founder, id, row.Label, "https://registry.example", null, default))).IsFailure);
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry with { File = file }, default))).IsSuccess);
        async Task<bool> Exists(string key) => await h.Run<IFileStorage, bool>(async storage =>
        {
            await using var stream = await storage.OpenAsync(key);
            return stream != null;
        });
        Task Cleanup() => h.Run<IVerificationFacade, int>(async f => { await f.ProcessEvidenceErasureAsync(); return 0; });
        var retry = new BusinessReview(await Version(), BusinessDecision.Proof, "Please attach a clearer copy.", null, false, []);
        Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, retry, default))).IsSuccess);
        var replacement = await h.UploadAsync(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="), "new.png", "image/png");
        entry = entry with { Version = await Version() };
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, entry with { File = replacement }, default))).IsSuccess);
        await Cleanup();
        Assert.False(await Exists(file.StorageKey));
        Assert.True(await Exists(replacement.StorageKey));
        var approve = Approval(await Version(), row.DocumentType);
        Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve, default))).IsFailure);
        Assert.True((await Run(h, f => f.PreviewAsync(founder, id, 1, default))).IsFailure);
        var preview = await Run(h, f => f.PreviewAsync(admin, id, 1, default));
        Assert.True(preview.IsSuccess, preview.Error.Message);
        approve = approve with { Version = await Version() };
        Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve, default))).IsSuccess);
        var renewal = entry with { Version = await Version() };
        Assert.True((await Run(h, f => f.SaveBusinessAsync(founder, id, renewal, default))).IsSuccess);
        await Cleanup();
        Assert.True(await Exists(replacement.StorageKey));
        approve = approve with { Version = await Version() };
        Assert.True((await Run(h, f => f.DecideBusinessAsync(admin, id, approve, default))).IsSuccess);
        await Cleanup();
        Assert.False(await Exists(replacement.StorageKey));
    }
}
