using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BeautyInRedAndGold.Migrations
{
    /// <inheritdoc />
    public partial class TestimonalArtistAndFeatured : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ArtistId",
                table: "Testimonials",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFeatured",
                table: "Testimonials",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Testimonials_ArtistId",
                table: "Testimonials",
                column: "ArtistId");

            migrationBuilder.AddForeignKey(
                name: "FK_Testimonials_AspNetUsers_ArtistId",
                table: "Testimonials",
                column: "ArtistId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Testimonials_AspNetUsers_ArtistId",
                table: "Testimonials");

            migrationBuilder.DropIndex(
                name: "IX_Testimonials_ArtistId",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "ArtistId",
                table: "Testimonials");

            migrationBuilder.DropColumn(
                name: "IsFeatured",
                table: "Testimonials");
        }
    }
}
