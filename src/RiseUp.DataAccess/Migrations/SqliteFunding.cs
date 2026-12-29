using Microsoft.EntityFrameworkCore;

namespace RiseUp.DataAccess.Migrations;

internal static class SqliteFunding
{
    internal static async Task UpgradeAsync(RiseUpDbContext db)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS FundingCases (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT,
                Version TEXT NOT NULL, RequestKey TEXT NOT NULL, ConnectionId INTEGER NOT NULL REFERENCES Connections(Id),
                FounderId INTEGER NOT NULL REFERENCES UserAccounts(Id), SenderId INTEGER NOT NULL REFERENCES UserAccounts(Id),
                ReviewerId INTEGER REFERENCES UserAccounts(Id), Agreement TEXT NOT NULL, Purpose TEXT NOT NULL,
                Beneficiary TEXT NOT NULL, AgreedOn TEXT NOT NULL, AmountPaisa INTEGER NOT NULL, PriorPaisa INTEGER NOT NULL,
                Stage INTEGER NOT NULL, Active INTEGER NOT NULL, OrderNumber TEXT, ProviderReference TEXT, MatchedReference TEXT,
                SenderLists INTEGER NOT NULL, SenderDiscloses INTEGER NOT NULL, FounderLists INTEGER NOT NULL, FounderDiscloses INTEGER NOT NULL,
                CONSTRAINT CK_Funding_Amount CHECK(AmountPaisa BETWEEN 1 AND 99999999999 AND PriorPaisa >= 0));
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingCases_ConnectionId ON FundingCases(ConnectionId) WHERE Active = 1;
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingCases_RequestKey ON FundingCases(RequestKey);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingCases_OrderNumber ON FundingCases(OrderNumber) WHERE OrderNumber IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingCases_ProviderReference ON FundingCases(ProviderReference) WHERE ProviderReference IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingCases_MatchedReference ON FundingCases(MatchedReference) WHERE MatchedReference IS NOT NULL;
            CREATE INDEX IF NOT EXISTS IX_FundingCases_FounderId ON FundingCases(FounderId);
            CREATE INDEX IF NOT EXISTS IX_FundingCases_SenderId ON FundingCases(SenderId);
            CREATE INDEX IF NOT EXISTS IX_FundingCases_ReviewerId ON FundingCases(ReviewerId);
            CREATE TABLE IF NOT EXISTS FundingPaymentAttempts (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT,
                FundingCaseId INTEGER NOT NULL REFERENCES FundingCases(Id) ON DELETE CASCADE, OrderNumber TEXT NOT NULL,
                AmountPaisa INTEGER NOT NULL, Status INTEGER NOT NULL, CheckedAtUtc TEXT, ProviderReference TEXT, Version TEXT NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingPaymentAttempts_OrderNumber ON FundingPaymentAttempts(OrderNumber);
            CREATE INDEX IF NOT EXISTS IX_FundingPaymentAttempts_FundingCaseId ON FundingPaymentAttempts(FundingCaseId);
            CREATE TABLE IF NOT EXISTS FundingEvents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT,
                FundingCaseId INTEGER NOT NULL REFERENCES FundingCases(Id) ON DELETE CASCADE, ActorId INTEGER,
                Action TEXT NOT NULL, Note TEXT, Reference TEXT, AmountPaisa INTEGER, ValueDate TEXT, Fingerprint TEXT);
            CREATE INDEX IF NOT EXISTS IX_FundingEvents_Reference ON FundingEvents(Reference);
            CREATE INDEX IF NOT EXISTS IX_FundingEvents_Fingerprint ON FundingEvents(Fingerprint);
            CREATE INDEX IF NOT EXISTS IX_FundingEvents_FundingCaseId ON FundingEvents(FundingCaseId);
            CREATE TABLE IF NOT EXISTS FundingDocuments (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT,
                FundingEventId INTEGER NOT NULL REFERENCES FundingEvents(Id) ON DELETE CASCADE, ProtectedPdf BLOB NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_FundingDocuments_FundingEventId ON FundingDocuments(FundingEventId);
            INSERT INTO FundingPaymentAttempts (FundingCaseId, OrderNumber, AmountPaisa, Status, ProviderReference, Version, CreatedAtUtc)
            SELECT f.Id, e.Note, f.AmountPaisa,
                CASE WHEN f.OrderNumber=e.Note AND f.Stage=2 THEN 0 WHEN f.OrderNumber=e.Note AND f.Stage=4 THEN 2 ELSE 1 END,
                CASE WHEN f.OrderNumber=e.Note THEN f.ProviderReference END, f.Version, e.CreatedAtUtc
            FROM FundingEvents e JOIN FundingCases f ON e.FundingCaseId=f.Id
            WHERE e.Action='Test checkout requested' AND e.Note LIKE 'RF-%'
                AND NOT EXISTS (SELECT 1 FROM FundingPaymentAttempts a WHERE a.OrderNumber=e.Note);
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS FundingAgreements (
                Id INTEGER PRIMARY KEY AUTOINCREMENT, CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT,
                InvestmentType TEXT NOT NULL, Round TEXT NOT NULL, PaymentDue TEXT,
                TotalPaisa INTEGER NOT NULL CHECK(TotalPaisa BETWEEN 1 AND 99999999999));
            """);
        var columns = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('FundingCases')").ToListAsync();
        if (!columns.Contains("ContractId"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE FundingCases ADD COLUMN ContractId INTEGER REFERENCES FundingAgreements(Id)");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS IX_FundingCases_ContractId ON FundingCases(ContractId)");
        if (!columns.Contains("PartialRefundPaisa"))
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE FundingCases ADD COLUMN PartialRefundPaisa INTEGER NOT NULL DEFAULT 0
                    CHECK(PartialRefundPaisa >= 0 AND PartialRefundPaisa < AmountPaisa);
                """);
        if (!columns.Contains("ReconciliationDueUtc"))
            await db.Database.ExecuteSqlRawAsync("""
                ALTER TABLE FundingCases ADD COLUMN ReconciliationDueUtc TEXT;
                UPDATE FundingCases SET MatchedReference = NULL WHERE Stage = 14;
                UPDATE FundingCases SET ReconciliationDueUtc = datetime(COALESCE(UpdatedAtUtc, CreatedAtUtc), '+3 days')
                WHERE ReviewerId IS NOT NULL AND EXISTS
                    (SELECT 1 FROM FundingPaymentAttempts a WHERE a.FundingCaseId = FundingCases.Id AND a.Status = 3);
                """);
        await tx.CommitAsync();
    }
}
