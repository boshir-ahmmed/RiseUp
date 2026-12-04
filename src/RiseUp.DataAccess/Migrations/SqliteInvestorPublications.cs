using Microsoft.EntityFrameworkCore;

namespace RiseUp.DataAccess.Migrations;

internal static class SqliteInvestorPublications
{
    internal static async Task UpgradeAsync(RiseUpDbContext db)
    {
        var database = db.Database;
        const string columnCheck = "SELECT COUNT(*) AS Value FROM pragma_table_info('Posts') WHERE name = 'InvestorId'";
        if (await database.SqlQueryRaw<int>(columnCheck).SingleAsync() != 0) return;

        // SQLite requires a table rebuild to make StartupId optional. Keep the original post IDs
        // and dependent rows, including reactions, comments, bookmarks and promotions.
        await database.OpenConnectionAsync();
        var foreignKeys = await database.SqlQueryRaw<long>("SELECT foreign_keys AS Value FROM pragma_foreign_keys").SingleAsync();
        try
        {
            await database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF");
            await using var tx = await database.BeginTransactionAsync();
            if (await database.SqlQueryRaw<int>(columnCheck).SingleAsync() == 0)
            {
                await database.ExecuteSqlRawAsync("""
                    CREATE TABLE Posts_New (
                        Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                        StartupId INTEGER NULL REFERENCES Startups(Id) ON DELETE CASCADE,
                        Category INTEGER NOT NULL, LiveTitle TEXT NULL, LiveBody TEXT NULL,
                        PendingTitle TEXT NULL, PendingBody TEXT NULL, PendingState INTEGER NOT NULL,
                        PendingReasonCode TEXT NULL, ImageStorageKey TEXT NULL, VideoMediaId INTEGER NULL,
                        PosterMediaId INTEGER NULL, VideoSeconds INTEGER NULL, PublishedAtUtc TEXT NULL,
                        IsHidden INTEGER NOT NULL, ViewCount INTEGER NOT NULL, ShareCount INTEGER NOT NULL,
                        CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NULL,
                        InvestorId INTEGER NULL REFERENCES InvestorProfiles(Id) ON DELETE RESTRICT,
                        CONSTRAINT CK_Posts_Publisher CHECK ((StartupId IS NULL) <> (InvestorId IS NULL))
                    );
                    INSERT INTO Posts_New SELECT Id, StartupId, Category, LiveTitle, LiveBody,
                        PendingTitle, PendingBody, PendingState, PendingReasonCode, ImageStorageKey,
                        VideoMediaId, PosterMediaId, VideoSeconds, PublishedAtUtc, IsHidden, ViewCount,
                        ShareCount, CreatedAtUtc, UpdatedAtUtc, NULL FROM Posts;
                    UPDATE sqlite_sequence SET seq = MAX(seq, COALESCE((SELECT seq FROM sqlite_sequence WHERE name='Posts'), 0))
                        WHERE name='Posts_New';
                    DROP TABLE Posts;
                    ALTER TABLE Posts_New RENAME TO Posts;
                    CREATE INDEX IX_Posts_StartupId_PublishedAtUtc ON Posts(StartupId, PublishedAtUtc);
                    CREATE INDEX IX_Posts_InvestorId_PublishedAtUtc ON Posts(InvestorId, PublishedAtUtc);
                    CREATE INDEX IX_Posts_VideoMediaId ON Posts(VideoMediaId);
                    CREATE INDEX IX_Posts_IsHidden_Category_PublishedAtUtc ON Posts(IsHidden, Category, PublishedAtUtc);
                    """);
                if (await database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM pragma_foreign_key_check").SingleAsync() != 0)
                    throw new InvalidOperationException("The posts upgrade found an invalid foreign key.");
            }
            await tx.CommitAsync();
        }
        finally
        {
            if (foreignKeys != 0) await database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON");
            await database.CloseConnectionAsync();
        }
    }
}
