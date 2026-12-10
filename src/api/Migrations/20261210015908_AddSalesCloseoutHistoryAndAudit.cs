using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Intranet.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesCloseoutHistoryAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAt",
                table: "PursuitCloseouts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedByEmail",
                table: "PursuitCloseouts",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedByName",
                table: "PursuitCloseouts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedByUserId",
                table: "PursuitCloseouts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PursuitCloseoutHistories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PursuitId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OpportunityId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ClosedByUserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ClosedByName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClosedByEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CleatusUpdated = table.Column<bool>(type: "boolean", nullable: false),
                    CleatusError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PursuitCloseoutHistories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesAuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UserEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PayloadSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Success = table.Column<bool>(type: "boolean", nullable: false),
                    Timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesAuditLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PursuitCloseoutHistories_ClosedAt",
                table: "PursuitCloseoutHistories",
                column: "ClosedAt");

            migrationBuilder.CreateIndex(
                name: "IX_PursuitCloseoutHistories_PursuitId",
                table: "PursuitCloseoutHistories",
                column: "PursuitId");

            migrationBuilder.CreateIndex(
                name: "IX_SalesAuditLogs_EntityType_EntityId",
                table: "SalesAuditLogs",
                columns: new[] { "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_SalesAuditLogs_Timestamp",
                table: "SalesAuditLogs",
                column: "Timestamp");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PursuitCloseoutHistories");

            migrationBuilder.DropTable(
                name: "SalesAuditLogs");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "PursuitCloseouts");

            migrationBuilder.DropColumn(
                name: "ClosedByEmail",
                table: "PursuitCloseouts");

            migrationBuilder.DropColumn(
                name: "ClosedByName",
                table: "PursuitCloseouts");

            migrationBuilder.DropColumn(
                name: "ClosedByUserId",
                table: "PursuitCloseouts");
        }
    }
}
