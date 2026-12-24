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
}
