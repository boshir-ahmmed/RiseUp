-- Apply after 20261209180609_FounderTeamVisibility. Safe to run again.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [Startups] ADD [BusinessChecklistConfirmedAtUtc] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [Startups] ADD [BusinessChecklistConfirmedByAccountId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [Startups] ADD [BusinessChecklistFingerprint] nvarchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [ProfileEvidence] ADD [ApprovedAtUtc] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [ProfileEvidence] ADD [ApprovedLegalName] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [ProfileEvidence] ADD [DocumentType] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [ProfileEvidence] ADD [RegistrySource] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    ALTER TABLE [ProfileEvidence] ADD [ReviewedAtUtc] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_ProfileEvidence_StartupId_LegalStructure_DocumentType] ON [ProfileEvidence] ([StartupId], [LegalStructure], [DocumentType]) WHERE [StartupId] IS NOT NULL AND [DocumentType] <> 0');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210102734_BusinessChecklistReview'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261210102734_BusinessChecklistReview', N'10.0.16');
END;

COMMIT;
GO
