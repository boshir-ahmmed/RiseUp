using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Facade.ConfidentialDocuments;
using RiseUp.Framework.Constants;
using RiseUp.Framework.Results;

namespace RiseUp.Facade.Tests;

public class LibraryWorkflowTests
{
    private sealed class Watermarker : IPdfWatermarker
    {
        public Action OnApply { get; set; } = () => { };
        public MemoryStream Copy { get; } = new();
        public Stream Apply(Stream input, string viewer, DateTime accessedAtUtc)
        {
            OnApply();
            return Copy;
        }
    }

    [Fact]
    public async Task RevocationWhilePreparingACopyDiscardsTheCopyAndWritesNoDownload()
    {
        var watermark = new Watermarker();
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IPdfWatermarker>(watermark));
        var owner = await h.Founder();
        var investor = await h.Investor();
        var recipient = investor.InvestorId!.Value;
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        var upload = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), "legal.pdf", "application/pdf");
        var id = (await Run(f => f.RegisterUploadAsync(owner, upload.FileName, DocumentKind.Legal, upload.SizeBytes, upload.StorageKey))).Value;
        await Run(f => f.ProcessScanQueueAsync());
        Assert.True((await Run(f => f.GrantAsync(owner, id, recipient))).IsSuccess);
        Assert.True((await Run(f => f.AcceptNdaAsync(investor, id, NdaAgreement.Version, default))).IsSuccess);
        watermark.OnApply = () =>
        {
            using var scope = h.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DataAccess.RiseUpDbContext>();
            db.DocumentAccessGrants.Single(g => g.DocumentId == id).RevokedAtUtc = h.Clock.UtcNow;
            db.SaveChanges();
        };
        var opened = await Run(f => f.OpenAsync(investor, id, default));
        Assert.True(opened.IsFailure);
        Assert.False(watermark.Copy.CanRead);
        Assert.False(await h.Db(db => db.AdminAudit.AnyAsync(a => a.Action == "Confidential document download" && a.Target == $"document:{id}")));
    }

    [Fact]
    public async Task PromptAndMissingContentNeverCountAsDownloads()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        var file = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), "notes.pdf", "application/pdf");
        var id = (await Run(f => f.RegisterUploadAsync(owner, file.FileName, DocumentKind.Supporting, file.SizeBytes, file.StorageKey))).Value;
        await Run(f => f.ProcessScanQueueAsync());
        var opened = await Run(f => f.OpenAsync(owner, id, default));
        Assert.True(opened.IsSuccess);
        await opened.Value.Content.DisposeAsync();
        Assert.True((await Run(f => f.NdaPromptAsync(owner, id, default))).IsFailure);
        using var scope = h.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IFileStorage>().DeleteAsync(file.StorageKey);
        Assert.True((await Run(f => f.OpenAsync(owner, id, default))).IsFailure);
        Assert.Equal(1, await h.Db(db => db.AdminAudit.CountAsync(a => a.Action == "Confidential document download" && a.Target == $"document:{id}")));
    }

    [Fact]
    public async Task UploadLimitsAndMetadataMatchTheDatabase()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        Task<Result<int>> Upload(string file, long size, string key, DocumentKind kind = DocumentKind.Supporting) =>
            h.Run<IDocumentFacade, Result<int>>(f => f.RegisterUploadAsync(owner, file, kind, size, key));
        var key = Guid.NewGuid().ToString("N");
        Assert.True((await Upload("empty.pdf", 0, key)).IsFailure);
        Assert.True((await Upload("bad.pdf", -1, key)).IsFailure);
        Assert.True((await Upload("report.pdf", 10, "")).IsFailure);
        Assert.True((await Upload(new string('x', 197) + ".pdf", 1, key)).IsFailure);
        Assert.True((await Upload("large.pdf", BusinessRules.SupportingDocMaxBytes + 1, key)).IsFailure);
        Assert.True((await Upload("large.pptx", BusinessRules.PitchDeckMaxBytes + 1, key, DocumentKind.PitchDeck)).IsFailure);
        Assert.True((await Upload("deck.pptx", BusinessRules.PitchDeckMaxBytes, key, DocumentKind.PitchDeck)).IsSuccess);
        Assert.True((await Upload("deck.pdf", 1, Guid.NewGuid().ToString("N"), DocumentKind.PitchDeck)).IsFailure);
        for (var i = 0; i < 10; i++)
            Assert.True((await Upload(new string('x', 196) + ".pdf", BusinessRules.SupportingDocMaxBytes, Guid.NewGuid().ToString("N"))).IsSuccess);
        Assert.True((await Upload("extra.pdf", 1, Guid.NewGuid().ToString("N"))).IsFailure);
        Assert.Equal(11, await h.Db(db => db.PrivateDocuments.CountAsync(d => d.StartupId == owner.StartupId)));
    }

    private sealed class BusyStorage(DataAccess.Services.LocalPrivateFileStorage files) : IFileStorage
    {
        public string? BusyKey { get; set; }
        public Task<string> SaveAsync(Stream content, string name, CancellationToken ct = default) => files.SaveAsync(content, name, ct);
        public Task<Stream?> OpenAsync(string key, CancellationToken ct = default) => files.OpenAsync(key, ct);
        public Task RestoreIfMissingAsync(string key, string path, CancellationToken ct = default) => files.RestoreIfMissingAsync(key, path, ct);
        public Task DeleteAsync(string key, CancellationToken ct = default) =>
            key == BusyKey ? throw new IOException("The test file is busy") : files.DeleteAsync(key, ct);
    }

    [Fact]
    public async Task OnlyOwnerCanRemoveSharedFileAndCleanupRetriesWithoutRestoringAccess()
    {
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IFileStorage, BusyStorage>());
        var owner = await h.Founder();
        var investor = await h.Investor();
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        var file = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), "old.pdf", "application/pdf");
        var id = (await Run(f => f.RegisterUploadAsync(owner, file.FileName, DocumentKind.PitchDeck, file.SizeBytes, file.StorageKey))).Value;
        await Run(f => f.ProcessScanQueueAsync());
        Assert.True((await Run(f => f.GrantAsync(owner, id, investor.InvestorId!.Value))).IsSuccess);
        foreach (var other in new[] { investor, await h.Team(), await h.PendingFounder(), Facade.Common.Actor.System, Facade.Common.Actor.Anonymous })
            Assert.True((await Run(f => f.DeleteAsync(other, id))).IsFailure);
        var allowed = await Run(f => f.OpenAsync(investor, id, default));
        Assert.True(allowed.IsSuccess);
        await allowed.Value.Content.DisposeAsync();
        var storage = Assert.IsType<BusyStorage>(h.Services.GetRequiredService<IFileStorage>());
        storage.BusyKey = file.StorageKey;
        Assert.True((await Run(f => f.DeleteAsync(owner, id))).IsSuccess);
        Assert.True((await Run(f => f.OpenAsync(investor, id, default))).IsFailure);
        Assert.False(await h.Db(db => db.DocumentAccessGrants.AnyAsync(g => g.DocumentId == id)));
        Assert.True(await h.Db(db => db.Outbox.AnyAsync(e => e.Type == "library.delete" && e.ProcessedAtUtc == null)));
        Assert.True((await Run(f => f.RegisterUploadAsync(owner, "replacement.pdf", DocumentKind.PitchDeck, 1, Guid.NewGuid().ToString("N")))).IsSuccess);
        storage.BusyKey = null;
        await Run(f => f.ProcessScanQueueAsync());
        Assert.False(await h.Db(db => db.Outbox.AnyAsync(e => e.Type == "library.delete" && e.ProcessedAtUtc == null)));
        await using var missing = await storage.OpenAsync(file.StorageKey);
        Assert.Null(missing);
        Assert.Equal(1, await h.Db(db => db.AdminAudit.CountAsync(a => a.Action == "Library document deleted" && a.Target == $"document:{id}")));
    }

    private sealed class CallbackScanner : IMalwareScanner
    {
        public Func<Task<ScanVerdict>> Next { get; set; } = () => Task.FromResult(ScanVerdict.Clean);
        public Task<ScanVerdict> ScanAsync(Stream content, CancellationToken ct = default) => Next();
    }

    [Fact]
    public async Task RemovalDuringScanAndUnavailableScannerDoNotStrandOtherUploads()
    {
        var scanner = new CallbackScanner();
        await using var h = await TestHost.CreateAsync(configure: services => services.AddSingleton<IMalwareScanner>(scanner));
        var owner = await h.Founder();
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        async Task<int> Upload(string name)
        {
            var file = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), name, "application/pdf");
            return (await Run(f => f.RegisterUploadAsync(owner, name, DocumentKind.Supporting, file.SizeBytes, file.StorageKey))).Value;
        }
        var removed = await Upload("removed.pdf");
        var pending = await Upload("retry.pdf");
        var infected = await Upload("infected.pdf");
        var clean = await Upload("clean.pdf");
        var calls = 0;
        scanner.Next = async () =>
        {
            switch (++calls)
            {
                case 1:
                    Assert.True((await Run(f => f.DeleteAsync(owner, removed))).IsSuccess);
                    return ScanVerdict.Clean;
                case 2: throw new IOException("Temporary scan failure");
                case 3: return ScanVerdict.Infected;
                default: return ScanVerdict.Clean;
            }
        };
        Assert.Equal(2, await Run(f => f.ProcessScanQueueAsync()));
        var rows = await Run(f => f.ListOwnAsync(owner));
        Assert.DoesNotContain(rows, d => d.Id == removed);
        Assert.Equal(ScanStatus.Pending, rows.Single(d => d.Id == pending).Scan);
        Assert.Equal(ScanStatus.Infected, rows.Single(d => d.Id == infected).Scan);
        Assert.Equal(ScanStatus.Clean, rows.Single(d => d.Id == clean).Scan);
        Assert.Equal(0, await Run(f => f.ProcessScanQueueAsync()));
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(1, await Run(f => f.ProcessScanQueueAsync()));
    }

    [Fact]
    public async Task ActiveSessionCannotUseEarlierVerificationOrEarlierDocumentCategory()
    {
        await using var h = await TestHost.CreateAsync();
        var owner = await h.Founder();
        var investor = await h.Investor();
        var recipient = investor.InvestorId!.Value;
        Task<T> Run<T>(Func<IDocumentFacade, Task<T>> call) => h.Run(call);
        var file = await h.UploadAsync("%PDF-1.4 sample"u8.ToArray(), "analysis.pdf", "application/pdf");
        var id = (await Run(f => f.RegisterUploadAsync(owner, file.FileName, DocumentKind.Supporting, file.SizeBytes, file.StorageKey))).Value;
        await Run(f => f.ProcessScanQueueAsync());
        var team = await h.Team();
        var unrelatedOwner = await h.PendingFounder();
        Assert.True((await Run(f => f.GrantAsync(team, id, recipient))).IsFailure);
        Assert.True((await Run(f => f.GrantAsync(unrelatedOwner, id, recipient))).IsFailure);
        Assert.True((await Run(f => f.GrantAsync(owner, id, recipient))).IsSuccess);
        Assert.True((await Run(f => f.OpenAsync(team, id, default))).IsFailure);

        using var active = h.Services.CreateScope();
        var library = active.ServiceProvider.GetRequiredService<IDocumentFacade>();
        Assert.True((await library.AuthorizeDownloadAsync(investor, id)).IsSuccess);
        Assert.True((await Run(f => f.SetKindAsync(owner, id, DocumentKind.Financial, default))).IsSuccess);
        Assert.Equal("nda_required", (await library.AuthorizeDownloadAsync(investor, id)).Error.Code);
        await h.Db(async db =>
        {
            (await db.InvestorProfiles.SingleAsync(i => i.Id == recipient)).VerifiedUntilUtc = h.Clock.UtcNow;
            return await db.SaveChangesAsync();
        });
        Assert.Empty(await library.ListSharedWithMeAsync(investor));
        Assert.True((await library.NdaPromptAsync(investor, id, default)).IsFailure);
        Assert.True((await library.AcceptNdaAsync(investor, id, NdaAgreement.Version, default)).IsFailure);
        Assert.Equal(ErrorCodes.ForbiddenDocument, (await library.AuthorizeDownloadAsync(investor, id)).Error.Code);
        Assert.True((await Run(f => f.RevokeAsync(owner, id, recipient))).IsSuccess);
    }
}
