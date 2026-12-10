using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Intranet.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesTestBenchRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SalesTestBenchRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UserEmail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    RequestText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    VariationsJson = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: false),
                    SummaryJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    VariationCount = table.Column<int>(type: "integer", nullable: false),
                    CombinedCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesTestBenchRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SalesTestBenchRuns_CreatedAt",
                table: "SalesTestBenchRuns",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SalesTestBenchRuns");
        }
    }
}
