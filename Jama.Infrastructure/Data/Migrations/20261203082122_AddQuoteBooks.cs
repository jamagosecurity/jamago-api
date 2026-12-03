using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jama.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddQuoteBooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cameras_Brand_Type_ModelNo",
                table: "Cameras");

            migrationBuilder.AddColumn<int>(
                name: "Catalogue",
                table: "Cameras",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Boqs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Cameras_Catalogue_Brand_Type_ModelNo",
                table: "Cameras",
                columns: new[] { "Catalogue", "Brand", "Type", "ModelNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Boqs_Kind_CreatedAt",
                table: "Boqs",
                columns: new[] { "Kind", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cameras_Catalogue_Brand_Type_ModelNo",
                table: "Cameras");

            migrationBuilder.DropIndex(
                name: "IX_Boqs_Kind_CreatedAt",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "Catalogue",
                table: "Cameras");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Boqs");

            migrationBuilder.CreateIndex(
                name: "IX_Cameras_Brand_Type_ModelNo",
                table: "Cameras",
                columns: new[] { "Brand", "Type", "ModelNo" },
                unique: true);
        }
    }
}
