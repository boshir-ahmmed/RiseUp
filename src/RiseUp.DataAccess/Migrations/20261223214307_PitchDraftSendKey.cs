using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class PitchDraftSendKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SendKey",
                table: "PitchDrafts",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PitchDrafts_StartupId_SendKey",
                table: "PitchDrafts",
                columns: new[] { "StartupId", "SendKey" },
                unique: true,
                filter: "[SendKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PitchDrafts_StartupId_SendKey",
                table: "PitchDrafts");

            migrationBuilder.DropColumn(
                name: "SendKey",
                table: "PitchDrafts");
        }
    }
}
