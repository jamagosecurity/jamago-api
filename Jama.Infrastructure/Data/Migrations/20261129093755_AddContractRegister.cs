using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jama.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddContractRegister : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ContractCreatedAt",
                table: "Boqs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ContractCreatedById",
                table: "Boqs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContractCreatedByName",
                table: "Boqs",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContractUpdatedAt",
                table: "Boqs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ContractUpdatedById",
                table: "Boqs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContractUpdatedByName",
                table: "Boqs",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ContractChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BoqId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoqNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ById = table.Column<Guid>(type: "uuid", nullable: false),
                    ByName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractChanges", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractChanges_BoqId_CreatedAt",
                table: "ContractChanges",
                columns: new[] { "BoqId", "CreatedAt" });

            // Contracts already saved on the contract screen before the register existed count as created. Their
            // date is the quotation's last save; who made them is unknown, so the name stays empty ("before
            // tracking" in the register).
            migrationBuilder.Sql(@"
                UPDATE ""Boqs""
                SET ""ContractCreatedAt"" = COALESCE(""UpdatedAt"", ""ApprovedAt"", ""CreatedAt"")
                WHERE ""ContractText"" IS NOT NULL
                  AND ""Status"" = 'Approved'
                  AND ""ContractCreatedAt"" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractChanges");

            migrationBuilder.DropColumn(
                name: "ContractCreatedAt",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "ContractCreatedById",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "ContractCreatedByName",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "ContractUpdatedAt",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "ContractUpdatedById",
                table: "Boqs");

            migrationBuilder.DropColumn(
                name: "ContractUpdatedByName",
                table: "Boqs");
        }
    }
}
