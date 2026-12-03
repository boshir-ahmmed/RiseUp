using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Media;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    // These keys identify only bundled fictional artwork. Private documents and user uploads
    // continue to use random keys. Each owner gets an independent, replaceable media record.
    private string NetworkArtKey(MediaAsset asset)
    {
        var identity = $"{networkEdition}|{NetworkVersion}|{asset.OwnerAccountId}|{asset.OwnerTeamAccountId}|{asset.OwnerStartupId}|{asset.Kind}|{asset.FileName}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
    }

    private async Task<MediaAsset> NetworkArtAsync(string source, MediaKind kind, int? startupId, int? accountId, int? teamId, CancellationToken ct)
    {
        var path = Path.Combine(seedOptions.Value.DemoMediaPath, source);
        var clip = source.EndsWith(".mp4", StringComparison.Ordinal);
        var asset = new MediaAsset { FileName = "network-" + source, Kind = kind, ContentType = clip ? "video/mp4" : "image/jpeg",
            SizeBytes = new FileInfo(path).Length, DurationSeconds = clip ? 9 : null, ScanStatus = ScanStatus.Clean,
            OwnerStartupId = startupId, OwnerAccountId = accountId, OwnerTeamAccountId = teamId };
        asset.StorageKey = NetworkArtKey(asset);
        await storage.RestoreIfMissingAsync(asset.StorageKey, path, ct);
        newFiles.Add(asset.StorageKey);
        db.MediaAssets.Add(asset);
        return asset;
    }

    private async Task RestoreNetworkArtAsync(CancellationToken ct)
    {
        var originals = await db.MediaAssets.AsNoTracking().Where(a => a.FileName.StartsWith("network-") &&
            a.DeletedAtUtc == null && a.ScanStatus == ScanStatus.Clean).ToListAsync(ct);
        foreach (var asset in originals)
        {
            var source = asset.FileName["network-".Length..];
            if (NetworkArtKey(asset) != asset.StorageKey || Path.GetFileName(source) != source) continue;
            var path = Path.Combine(seedOptions.Value.DemoMediaPath, source);
            if (File.Exists(path)) await storage.RestoreIfMissingAsync(asset.StorageKey, path, ct);
        }
    }
}
