using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jama.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSiteVisitPhotoFrame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "CropX",
                table: "SiteVisitMedia",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "CropY",
                table: "SiteVisitMedia",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "CropZoom",
                table: "SiteVisitMedia",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Rotation",
                table: "SiteVisitMedia",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CropX",
                table: "SiteVisitMedia");

            migrationBuilder.DropColumn(
                name: "CropY",
                table: "SiteVisitMedia");

            migrationBuilder.DropColumn(
                name: "CropZoom",
                table: "SiteVisitMedia");

            migrationBuilder.DropColumn(
                name: "Rotation",
                table: "SiteVisitMedia");
        }
    }
}
