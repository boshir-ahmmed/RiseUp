using Microsoft.EntityFrameworkCore;
namespace RiseUp.DataAccess.Migrations;

// Schema identifiers below are compile-time constants, never user input.
#pragma warning disable EF1002
internal static class SqliteProfileTrust
{
    public static async Task UpgradeAsync(RiseUpDbContext db)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var additions = new Dictionary<string, string[]>
        {
            ["Startups"] = ["Country TEXT NOT NULL DEFAULT ''", "City TEXT NOT NULL DEFAULT ''", "ProductStage INTEGER NULL", "PublicationStatus INTEGER NOT NULL DEFAULT 0", "LegalStructure INTEGER NOT NULL DEFAULT 0", "IsRaising INTEGER NOT NULL DEFAULT 0"],
            ["StartupMetrics"] = ["Period TEXT NULL"],
            ["UserAccounts"] = ["HideContactPhone INTEGER NOT NULL DEFAULT 0"],
            ["TeamAccounts"] = ["ListingApprovedAtUtc TEXT NULL", "IdentityVerifiedUntilUtc TEXT NULL", "IsCofounder INTEGER NOT NULL DEFAULT 0", "ShowOnStartupPage INTEGER NOT NULL DEFAULT 1"],
            ["InvestorProfiles"] = ["AffiliationVerified INTEGER NOT NULL DEFAULT 0", "AnyIndustry INTEGER NOT NULL DEFAULT 0", "AnyStage INTEGER NOT NULL DEFAULT 0", "NoFeePledgeAcceptedAtUtc TEXT NULL"],
            ["InvestorClaims"] = ["CompanyPublicationApprovedAtUtc TEXT NULL"],
            ["InvestmentRevisions"] = ["CompanyApprovedAmount INTEGER NOT NULL DEFAULT 0", "CompanyApprovedPublication INTEGER NOT NULL DEFAULT 0", "InvestorApprovedAmount INTEGER NOT NULL DEFAULT 0", "InvestorApprovedPublication INTEGER NOT NULL DEFAULT 0"]
        };
        foreach (var (table, columns) in additions)
        {
            // Identifiers and definitions come only from the constant schema above.
            var existing = await db.Database.SqlQueryRaw<string>($"SELECT name AS Value FROM pragma_table_info('{table}')").ToListAsync();
            foreach (var column in columns)
            {
                var name = column.Split(' ')[0];
                if (existing.Contains(name)) continue;
                await db.Database.ExecuteSqlRawAsync($"ALTER TABLE {table} ADD COLUMN {column}");
                if (table == "Startups" && name == "PublicationStatus")
                {
                    await db.Database.ExecuteSqlRawAsync("UPDATE Startups SET PublicationStatus = 1 WHERE VerificationStatus IN (1, 2)");
                    await db.Database.ExecuteSqlRawAsync("UPDATE PostComments SET AuthorName = (SELECT COALESCE(PublicName, 'Founder') FROM UserAccounts WHERE Id = PostComments.AuthorAccountId) WHERE AuthorAccountId IN (SELECT Id FROM UserAccounts WHERE PrimaryRole = 1)");
                    await db.Database.ExecuteSqlRawAsync("UPDATE Messages SET AuthorName = (SELECT COALESCE(PublicName, 'Founder') FROM UserAccounts WHERE Id = Messages.AuthorAccountId) WHERE AuthorAccountId IN (SELECT Id FROM UserAccounts WHERE PrimaryRole = 1)");
                    await db.Database.ExecuteSqlRawAsync("UPDATE PitchQuestions SET AskerName = (SELECT COALESCE(PublicName, 'Founder') FROM UserAccounts WHERE Id = PitchQuestions.AskedByAccountId) WHERE AskedByAccountId IN (SELECT Id FROM UserAccounts WHERE PrimaryRole = 1)");
                    await db.Database.ExecuteSqlRawAsync("UPDATE Meetings SET ProposedByName = (SELECT COALESCE(PublicName, 'Founder') FROM UserAccounts WHERE Id = Meetings.ProposedByAccountId) WHERE ProposedByAccountId IN (SELECT Id FROM UserAccounts WHERE PrimaryRole = 1)");
                }
            }
        }
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS ProfileEvidence (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                AccountId INTEGER NULL REFERENCES UserAccounts(Id) ON DELETE RESTRICT,
                TeamAccountId INTEGER NULL REFERENCES TeamAccounts(Id) ON DELETE RESTRICT,
                StartupId INTEGER NULL REFERENCES Startups(Id) ON DELETE RESTRICT,
                InvestorId INTEGER NULL REFERENCES InvestorProfiles(Id) ON DELETE RESTRICT,
                Label TEXT NOT NULL, ReferenceUrl TEXT NULL, StorageKey TEXT NULL, FileName TEXT NULL,
                LegalStructure INTEGER NOT NULL, Required INTEGER NOT NULL, AwaitingReview INTEGER NOT NULL,
                ApprovedStorageKey TEXT NULL, ApprovedReferenceUrl TEXT NULL, Approved INTEGER NOT NULL,
                ExpiresAtUtc TEXT NULL, OpenedByAccountId INTEGER NULL, ReviewerAccountId INTEGER NULL,
                ReviewNote TEXT NULL, Version TEXT NOT NULL, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NULL);
            CREATE INDEX IF NOT EXISTS IX_ProfileEvidence_AccountId ON ProfileEvidence(AccountId);
            CREATE INDEX IF NOT EXISTS IX_ProfileEvidence_StartupId ON ProfileEvidence(StartupId);
            CREATE INDEX IF NOT EXISTS IX_ProfileEvidence_InvestorId ON ProfileEvidence(InvestorId);
            CREATE INDEX IF NOT EXISTS IX_ProfileEvidence_TeamAccountId ON ProfileEvidence(TeamAccountId);
            CREATE TABLE IF NOT EXISTS NdaAcceptances (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                StartupId INTEGER NOT NULL REFERENCES Startups(Id) ON DELETE RESTRICT,
                InvestorId INTEGER NOT NULL REFERENCES InvestorProfiles(Id) ON DELETE RESTRICT,
                AgreementVersion TEXT NOT NULL, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_NdaAcceptances_StartupId_InvestorId_AgreementVersion ON NdaAcceptances(StartupId, InvestorId, AgreementVersion);
            CREATE INDEX IF NOT EXISTS IX_NdaAcceptances_InvestorId ON NdaAcceptances(InvestorId);
            """);
        await transaction.CommitAsync();
    }
}
