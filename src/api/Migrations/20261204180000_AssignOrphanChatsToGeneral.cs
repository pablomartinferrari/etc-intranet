using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intranet.Api.Migrations
{
    /// <inheritdoc />
    public partial class AssignOrphanChatsToGeneral : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO "AgenticProjects" ("Id", "OwnerOid", "Name", "Instructions", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), o."OwnerOid", 'General', '', NOW(), NOW()
                FROM (
                    SELECT DISTINCT "OwnerOid"
                    FROM "AgenticChats"
                    WHERE "ProjectId" IS NULL
                ) o
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "AgenticProjects" p
                    WHERE p."OwnerOid" = o."OwnerOid" AND p."Name" = 'General'
                );

                UPDATE "AgenticChats" c
                SET "ProjectId" = p."Id",
                    "UpdatedAt" = NOW()
                FROM "AgenticProjects" p
                WHERE c."ProjectId" IS NULL
                  AND p."OwnerOid" = c."OwnerOid"
                  AND p."Name" = 'General';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
