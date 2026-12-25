using Microsoft.EntityFrameworkCore;
namespace RiseUp.DataAccess.Migrations;

#pragma warning disable EF1002 // All schema identifiers and definitions below are compile-time constants.
internal static class SqliteBusinessChecklist
{
    public static async Task UpgradeAsync(RiseUpDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var additions = new Dictionary<string, string[]>
        {
            ["Startups"] = ["BusinessChecklistFingerprint TEXT NULL", "BusinessChecklistConfirmedAtUtc TEXT NULL", "BusinessChecklistConfirmedByAccountId INTEGER NULL"],
            ["ProfileEvidence"] = ["DocumentType INTEGER NOT NULL DEFAULT 0", "ApprovedLegalName TEXT NULL", "ApprovedAtUtc TEXT NULL", "ReviewedAtUtc TEXT NULL", "RegistrySource TEXT NULL",
                "DraftDetails TEXT NULL", "SubmittedDetails TEXT NULL", "ApprovedDetails TEXT NULL",
                "SubmittedAtUtc TEXT NULL", "Decision INTEGER NOT NULL DEFAULT 0"]
        };
        foreach (var (table, columns) in additions)
        {
            var existing = await db.Database.SqlQueryRaw<string>($"SELECT name AS Value FROM pragma_table_info('{table}')").ToListAsync();
            foreach (var column in columns)
                if (!existing.Contains(column.Split(' ')[0])) await db.Database.ExecuteSqlRawAsync($"ALTER TABLE {table} ADD COLUMN {column}");
        }
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS IX_ProfileEvidence_StartupId_LegalStructure_DocumentType ON ProfileEvidence(StartupId, LegalStructure, DocumentType) WHERE StartupId IS NOT NULL AND DocumentType <> 0");
        await transaction.CommitAsync();
    }
}
#pragma warning restore EF1002
