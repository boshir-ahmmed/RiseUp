using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class InvestorPublications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_Posts_Startups_StartupId", table: "Posts");

            migrationBuilder.AlterColumn<int>(
                name: "StartupId",
                table: "Posts",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");


            migrationBuilder.AddForeignKey(name: "FK_Posts_Startups_StartupId", table: "Posts", column: "StartupId",
                principalTable: "Startups", principalColumn: "Id", onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddColumn<int>(
                name: "InvestorId",
                table: "Posts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Posts_InvestorId_PublishedAtUtc",
                table: "Posts",
                columns: new[] { "InvestorId", "PublishedAtUtc" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Posts_Publisher",
                table: "Posts",
                sql: "([StartupId] IS NULL AND [InvestorId] IS NOT NULL) OR ([StartupId] IS NOT NULL AND [InvestorId] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Posts_InvestorProfiles_InvestorId",
                table: "Posts",
                column: "InvestorId",
                principalTable: "InvestorProfiles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM Posts WHERE InvestorId IS NOT NULL) THROW 51001, 'Investor publications exist. Rollback would remove their authors.', 1;");
            migrationBuilder.DropForeignKey(
                name: "FK_Posts_InvestorProfiles_InvestorId",
                table: "Posts");

            migrationBuilder.DropIndex(
                name: "IX_Posts_InvestorId_PublishedAtUtc",
                table: "Posts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Posts_Publisher",
                table: "Posts");

            migrationBuilder.DropColumn(
                name: "InvestorId",
                table: "Posts");

            migrationBuilder.DropForeignKey(name: "FK_Posts_Startups_StartupId", table: "Posts");

            migrationBuilder.AlterColumn<int>(
                name: "StartupId",
                table: "Posts",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddForeignKey(name: "FK_Posts_Startups_StartupId", table: "Posts", column: "StartupId",
                principalTable: "Startups", principalColumn: "Id", onDelete: ReferentialAction.Cascade);

        }
    }
}
