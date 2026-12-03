using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class FundingInTaka : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("EXEC(N'" + FundingCurrencyV1.ConvertToTaka + "')");
            foreach (var sql in FundingCurrencyV1.DemoTextUpdates(sqlServer: true, forward: true))
                migrationBuilder.Sql(sql);
            migrationBuilder.DropCheckConstraint(
                name: "CK_PitchPackage_Amounts",
                table: "PitchPackages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Investor_TicketRange",
                table: "InvestorProfiles");

            migrationBuilder.RenameColumn(
                name: "FundingGoalUsd",
                table: "Startups",
                newName: "FundingGoalBdt");

            migrationBuilder.RenameColumn(
                name: "ValuationUsd",
                table: "PitchPackages",
                newName: "ValuationBdt");

            migrationBuilder.RenameColumn(
                name: "MinTicketUsd",
                table: "PitchPackages",
                newName: "MinTicketBdt");

            migrationBuilder.RenameColumn(
                name: "AskAmountUsd",
                table: "PitchPackages",
                newName: "AskAmountBdt");

            migrationBuilder.RenameColumn(
                name: "TicketMinUsd",
                table: "InvestorProfiles",
                newName: "TicketMinBdt");

            migrationBuilder.RenameColumn(
                name: "TicketMaxUsd",
                table: "InvestorProfiles",
                newName: "TicketMaxBdt");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PitchPackage_Amounts",
                table: "PitchPackages",
                sql: "[AskAmountBdt] >= 0 AND [ValuationBdt] >= 0 AND [MinTicketBdt] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Investor_TicketRange",
                table: "InvestorProfiles",
                sql: "[TicketMinBdt] <= [TicketMaxBdt]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("EXEC(N'" + FundingCurrencyV1.ConvertToDollars + "')");
            foreach (var sql in FundingCurrencyV1.DemoTextUpdates(sqlServer: true, forward: false))
                migrationBuilder.Sql(sql);
            migrationBuilder.DropCheckConstraint(
                name: "CK_PitchPackage_Amounts",
                table: "PitchPackages");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Investor_TicketRange",
                table: "InvestorProfiles");

            migrationBuilder.RenameColumn(
                name: "FundingGoalBdt",
                table: "Startups",
                newName: "FundingGoalUsd");

            migrationBuilder.RenameColumn(
                name: "ValuationBdt",
                table: "PitchPackages",
                newName: "ValuationUsd");

            migrationBuilder.RenameColumn(
                name: "MinTicketBdt",
                table: "PitchPackages",
                newName: "MinTicketUsd");

            migrationBuilder.RenameColumn(
                name: "AskAmountBdt",
                table: "PitchPackages",
                newName: "AskAmountUsd");

            migrationBuilder.RenameColumn(
                name: "TicketMinBdt",
                table: "InvestorProfiles",
                newName: "TicketMinUsd");

            migrationBuilder.RenameColumn(
                name: "TicketMaxBdt",
                table: "InvestorProfiles",
                newName: "TicketMaxUsd");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PitchPackage_Amounts",
                table: "PitchPackages",
                sql: "[AskAmountUsd] >= 0 AND [ValuationUsd] >= 0 AND [MinTicketUsd] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Investor_TicketRange",
                table: "InvestorProfiles",
                sql: "[TicketMinUsd] <= [TicketMaxUsd]");
        }
    }
}
