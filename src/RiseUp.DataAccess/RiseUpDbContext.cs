using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Media;
using RiseUp.Entities.Pitching;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Payments;
using RiseUp.Entities.Promotions;
using RiseUp.Entities.Social;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Wallets;
using RiseUp.Framework.Time;

namespace RiseUp.DataAccess;

public class RiseUpDbContext(DbContextOptions<RiseUpDbContext> options, IClock clock) : DbContext(options)
{
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<AccountToken> AccountTokens => Set<AccountToken>();
    public DbSet<Startup> Startups => Set<Startup>();
    public DbSet<StartupMetric> StartupMetrics => Set<StartupMetric>();
    public DbSet<ProfileViewEvent> ProfileViewEvents => Set<ProfileViewEvent>();
    public DbSet<TeamAccount> TeamAccounts => Set<TeamAccount>();
    public DbSet<PrivateDocument> PrivateDocuments => Set<PrivateDocument>();
    public DbSet<DocumentAccessGrant> DocumentAccessGrants => Set<DocumentAccessGrant>();
    public DbSet<InvestorProfile> InvestorProfiles => Set<InvestorProfile>();
    public DbSet<InvestorClaim> InvestorClaims => Set<InvestorClaim>();
    public DbSet<VerificationApplication> VerificationApplications => Set<VerificationApplication>();
    public DbSet<VerificationDocument> VerificationDocuments => Set<VerificationDocument>();
    public DbSet<OwnershipTransferCase> OwnershipTransferCases => Set<OwnershipTransferCase>();
    public DbSet<InvestmentRevision> InvestmentRevisions => Set<InvestmentRevision>();
    public DbSet<FundingPaymentAttempt> FundingPaymentAttempts => Set<FundingPaymentAttempt>();
    public DbSet<FundingCase> FundingCases => Set<FundingCase>();
    public DbSet<FundingEvent> FundingEvents => Set<FundingEvent>();
    public DbSet<FundingDocument> FundingDocuments => Set<FundingDocument>();
    public DbSet<ConnectionRequest> ConnectionRequests => Set<ConnectionRequest>();
    public DbSet<StartupInvestorConnection> Connections => Set<StartupInvestorConnection>();
    public DbSet<BlockRelationship> Blocks => Set<BlockRelationship>();
    public DbSet<InvitationDailyCounter> InvitationDailyCounters => Set<InvitationDailyCounter>();
    public DbSet<PitchDraft> PitchDrafts => Set<PitchDraft>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMember> ConversationMembers => Set<ConversationMember>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<StartupPost> Posts => Set<StartupPost>();
    public DbSet<PostReaction> PostReactions => Set<PostReaction>();
    public DbSet<PostComment> PostComments => Set<PostComment>();
    public DbSet<StartupWallet> Wallets => Set<StartupWallet>();
    public DbSet<TokenLedgerEntry> TokenLedger => Set<TokenLedgerEntry>();
    public DbSet<TokenPackage> TokenPackages => Set<TokenPackage>();
    public DbSet<PaymentOrder> PaymentOrders => Set<PaymentOrder>();
    public DbSet<PaymentProviderEvent> PaymentProviderEvents => Set<PaymentProviderEvent>();
    public DbSet<PromotionPackage> PromotionPackages => Set<PromotionPackage>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<UserReport> Reports => Set<UserReport>();
    public DbSet<AdminActionAudit> AdminAudit => Set<AdminActionAudit>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OutboxEvent> Outbox => Set<OutboxEvent>();
    // v3/v4
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<MemberProfile> MemberProfiles => Set<MemberProfile>();
    public DbSet<NameChangeRequest> NameChangeRequests => Set<NameChangeRequest>();
    public DbSet<PitchPackage> PitchPackages => Set<PitchPackage>();
    public DbSet<PitchSlide> PitchSlides => Set<PitchSlide>();
    public DbSet<UseOfFundsItem> UseOfFunds => Set<UseOfFundsItem>();
    public DbSet<PitchTeamMember> PitchTeamMembers => Set<PitchTeamMember>();
    public DbSet<PitchFaq> PitchFaqs => Set<PitchFaq>();
    public DbSet<PitchDocument> PitchDocuments => Set<PitchDocument>();
    public DbSet<PitchInfoItem> PitchInfoItems => Set<PitchInfoItem>();
    public DbSet<PitchQuestion> PitchQuestions => Set<PitchQuestion>();
    public DbSet<PitchEngagement> PitchEngagements => Set<PitchEngagement>();
    public DbSet<ShortlistEntry> Shortlist => Set<ShortlistEntry>();
    public DbSet<Meeting> Meetings => Set<Meeting>();
    public DbSet<SavedPost> SavedPosts => Set<SavedPost>();

    // The development SQLite store uses EnsureCreated, while SQL Server uses versioned migrations.
    public async Task InitializeDemoDatabaseAsync()
    {
        await Database.EnsureCreatedAsync();
        await Migrations.SqliteInvestorPublications.UpgradeAsync(this);
        await using var transaction = await Database.BeginTransactionAsync();
        var columns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('VerificationDocuments')").ToListAsync();
        if (!columns.Contains("Retention"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE VerificationDocuments ADD COLUMN Retention INTEGER NOT NULL DEFAULT 0");
        var hasPublicName = await Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('UserAccounts') WHERE name = 'PublicName'").SingleAsync();
        if (hasPublicName == 0)
            await Database.ExecuteSqlRawAsync("ALTER TABLE UserAccounts ADD COLUMN PublicName TEXT NULL");
        var accountColumns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('UserAccounts')").ToListAsync();
        if (!accountColumns.Contains("VerifiedPhone"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE UserAccounts ADD COLUMN VerifiedPhone TEXT NULL");
        if (!accountColumns.Contains("PhoneChallenge"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE UserAccounts ADD COLUMN PhoneChallenge TEXT NULL");
        if (!accountColumns.Contains("PendingPhone"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE UserAccounts ADD COLUMN PendingPhone TEXT NULL");
        if (!accountColumns.Contains("PhoneRequestedAtUtc"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE UserAccounts ADD COLUMN PhoneRequestedAtUtc TEXT NULL");
        var profileColumns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('MemberProfiles')").ToListAsync();
        if (!profileColumns.Contains("ProfessionalJson"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN ProfessionalJson TEXT NULL");
        if (!profileColumns.Contains("ReviewedPortraitId"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN ReviewedPortraitId INTEGER NULL");
        if (!profileColumns.Contains("LogoMediaId"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE MemberProfiles ADD COLUMN LogoMediaId INTEGER NULL");
        var messageColumns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('Messages')").ToListAsync();
        if (!messageColumns.Contains("AttachmentId"))
        {
            await Database.ExecuteSqlRawAsync("ALTER TABLE Messages ADD COLUMN AttachmentId INTEGER NULL REFERENCES MediaAssets(Id) ON DELETE RESTRICT");
            await Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IX_Messages_AttachmentId ON Messages(AttachmentId)");
        }
        var teamColumns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('TeamAccounts')").ToListAsync();
        if (!teamColumns.Contains("GroupMode"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE TeamAccounts ADD COLUMN GroupMode INTEGER NOT NULL DEFAULT 0");
        if (!teamColumns.Contains("SessionVersion"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE TeamAccounts ADD COLUMN SessionVersion INTEGER NOT NULL DEFAULT 0");
        var draftColumns = await Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('PitchDrafts')").ToListAsync();
        if (draftColumns.Count > 0 && !draftColumns.Contains("SendKey"))
            await Database.ExecuteSqlRawAsync("ALTER TABLE PitchDrafts ADD COLUMN SendKey TEXT NULL");
        if (draftColumns.Count > 0)
            await Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS IX_PitchDrafts_StartupId_SendKey ON PitchDrafts(StartupId, SendKey) WHERE SendKey IS NOT NULL");

        var hasContacts = await Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = 'AccountContacts'").SingleAsync();
        if (hasContacts == 0)
            foreach (var sql in Migrations.AccountContactSchemaV1.Install(sqlite: true))
                await Database.ExecuteSqlRawAsync(sql);
        var hasInfoItems = await Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = 'PitchInfoItems'").SingleAsync();
        if (hasInfoItems == 0)
        {
            await Database.ExecuteSqlRawAsync("""
                CREATE TABLE PitchInfoItems (
                    Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                    RequestId INTEGER NOT NULL REFERENCES ConnectionRequests(Id) ON DELETE CASCADE,
                    Prompt TEXT NOT NULL, ReplyText TEXT NULL, AnsweredAtUtc TEXT NULL,
                    ReplyMediaId INTEGER NULL REFERENCES MediaAssets(Id) ON DELETE RESTRICT,
                    CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NULL);
                CREATE INDEX IX_PitchInfoItems_RequestId ON PitchInfoItems(RequestId);
                CREATE UNIQUE INDEX IX_PitchInfoItems_ReplyMediaId ON PitchInfoItems(ReplyMediaId);
                """);
            await Database.ExecuteSqlRawAsync(Migrations.PitchInformationSchemaV1.ImportRequests);
        }
        var hasDollarFunding = await Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS Value FROM pragma_table_info('Startups') WHERE name = 'FundingGoalUsd'").SingleAsync();
        if (hasDollarFunding != 0)
        {
            await Database.ExecuteSqlRawAsync(Migrations.FundingCurrencyV1.ConvertToTaka);
            await Database.ExecuteSqlRawAsync(Migrations.FundingCurrencyV1.RenameSqliteColumns);
            foreach (var sql in Migrations.FundingCurrencyV1.DemoTextUpdates(sqlServer: false, forward: true))
                await Database.ExecuteSqlRawAsync(sql);
        }
        await Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS InvestmentRevisions (
                Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                ConnectionId INTEGER NOT NULL REFERENCES Connections(Id) ON DELETE RESTRICT,
                PreviousRevisionId INTEGER NOT NULL, AmountPaisa INTEGER NOT NULL CHECK (AmountPaisa > 0),
                AsOf TEXT NOT NULL, ProposedByAccountId INTEGER NOT NULL REFERENCES UserAccounts(Id) ON DELETE RESTRICT,
                DecidedByAccountId INTEGER NULL REFERENCES UserAccounts(Id) ON DELETE RESTRICT,
                Decision INTEGER NOT NULL, EvidenceKey TEXT NULL, EvidenceOpenedByAccountId INTEGER NULL, Version TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL, UpdatedAtUtc TEXT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_InvestmentRevisions_ConnectionId_PreviousRevisionId ON InvestmentRevisions(ConnectionId, PreviousRevisionId);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_InvestmentRevisions_ConnectionId ON InvestmentRevisions(ConnectionId) WHERE Decision = 0;
            CREATE INDEX IF NOT EXISTS IX_InvestmentRevisions_ProposedByAccountId ON InvestmentRevisions(ProposedByAccountId);
            CREATE INDEX IF NOT EXISTS IX_InvestmentRevisions_DecidedByAccountId ON InvestmentRevisions(DecidedByAccountId);
            """);
        await transaction.CommitAsync();
        await Migrations.SqliteProfileTrust.UpgradeAsync(this);
        await Migrations.SqliteBusinessChecklist.UpgradeAsync(this);
        await Migrations.SqliteFunding.UpgradeAsync(this);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RiseUpDbContext).Assembly);

        var isSqlite = Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
        foreach (var type in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(IConcurrencyAware).IsAssignableFrom(type.ClrType))
                modelBuilder.Entity(type.ClrType).Property(nameof(IConcurrencyAware.Version)).IsConcurrencyToken();
            // SQLite (demo/tests only) stores decimal as TEXT, which breaks numeric CHECK constraints and ordering.
            if (isSqlite)
                foreach (var p in type.GetProperties().Where(p => p.ClrType == typeof(decimal)))
                    modelBuilder.Entity(type.ClrType).Property(p.Name).HasConversion<double>();
        }
    }

    /// <summary>Stamps audit times and rotates concurrency tokens; the Unit of Work is the only caller.</summary>
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.CreatedAtUtc == default) entry.Entity.CreatedAtUtc = now;
            if (entry.State == EntityState.Modified) entry.Entity.UpdatedAtUtc = now;
        }
        foreach (var entry in ChangeTracker.Entries<IConcurrencyAware>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified) entry.Entity.Version = Guid.NewGuid();
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
