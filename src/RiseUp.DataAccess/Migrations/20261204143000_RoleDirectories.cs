using Microsoft.EntityFrameworkCore.Migrations;

namespace RiseUp.DataAccess.Migrations;

public partial class RoleDirectories : Migration
{
    // CREATE VIEW must start its own batch, including in EF's idempotent migration scripts.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            EXEC(N'CREATE VIEW dbo.FounderDirectory AS
                SELECT u.Id AS AccountId, u.FullName, u.Email, u.EmailVerified, u.IsSuspended, u.DeletedAtUtc,
                       s.Id AS StartupId, s.Name AS StartupName
                FROM dbo.UserAccounts AS u
                LEFT JOIN dbo.Startups AS s ON s.OwnerAccountId = u.Id
                WHERE u.PrimaryRole = 1');
            """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE VIEW dbo.InvestorDirectory AS
                SELECT u.Id AS AccountId, u.FullName, u.Email, u.EmailVerified, u.IsSuspended, u.DeletedAtUtc,
                       i.Id AS InvestorId, i.Affiliation, i.InvestorType, i.ReceivePitches
                FROM dbo.UserAccounts AS u
                LEFT JOIN dbo.InvestorProfiles AS i ON i.AccountId = u.Id
                WHERE u.PrimaryRole = 2');
            """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE VIEW dbo.TeamDirectory AS
                SELECT t.Id AS TeamAccountId, t.FullName, t.Email, t.Username, t.Designation, t.Status,
                       t.GroupMode, t.StartupId, s.Name AS StartupName
                FROM dbo.TeamAccounts AS t
                INNER JOIN dbo.Startups AS s ON s.Id = t.StartupId');
            """);
        migrationBuilder.Sql("""
            EXEC(N'CREATE VIEW dbo.AdminDirectory AS
                SELECT u.Id AS AccountId, u.FullName, u.Email, u.AdminRole, u.EmailVerified,
                       u.IsSuspended, u.DeletedAtUtc
                FROM dbo.UserAccounts AS u
                WHERE u.PrimaryRole = 4');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP VIEW dbo.AdminDirectory");
        migrationBuilder.Sql("DROP VIEW dbo.TeamDirectory");
        migrationBuilder.Sql("DROP VIEW dbo.InvestorDirectory");
        migrationBuilder.Sql("DROP VIEW dbo.FounderDirectory");
    }
}
