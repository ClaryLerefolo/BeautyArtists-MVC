using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BeautyInRedAndGold.Migrations
{
    /// <inheritdoc />
    public partial class FixCampaignWinners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ReferralCampainWinners_AspNetUsers_UserId",
                table: "ReferralCampainWinners");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ReferralCampainWinners",
                table: "ReferralCampainWinners");

            migrationBuilder.RenameTable(
                name: "ReferralCampainWinners",
                newName: "ReferralCampaignWinners");

            migrationBuilder.RenameIndex(
                name: "IX_ReferralCampainWinners_WeekStartDate_Rank",
                table: "ReferralCampaignWinners",
                newName: "IX_ReferralCampaignWinners_WeekStartDate_Rank");

            migrationBuilder.RenameIndex(
                name: "IX_ReferralCampainWinners_UserId",
                table: "ReferralCampaignWinners",
                newName: "IX_ReferralCampaignWinners_UserId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ReferralCampaignWinners",
                table: "ReferralCampaignWinners",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ReferralCampaignWinners_AspNetUsers_UserId",
                table: "ReferralCampaignWinners",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ReferralCampaignWinners_AspNetUsers_UserId",
                table: "ReferralCampaignWinners");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ReferralCampaignWinners",
                table: "ReferralCampaignWinners");

            migrationBuilder.RenameTable(
                name: "ReferralCampaignWinners",
                newName: "ReferralCampainWinners");

            migrationBuilder.RenameIndex(
                name: "IX_ReferralCampaignWinners_WeekStartDate_Rank",
                table: "ReferralCampainWinners",
                newName: "IX_ReferralCampainWinners_WeekStartDate_Rank");

            migrationBuilder.RenameIndex(
                name: "IX_ReferralCampaignWinners_UserId",
                table: "ReferralCampainWinners",
                newName: "IX_ReferralCampainWinners_UserId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ReferralCampainWinners",
                table: "ReferralCampainWinners",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ReferralCampainWinners_AspNetUsers_UserId",
                table: "ReferralCampainWinners",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
