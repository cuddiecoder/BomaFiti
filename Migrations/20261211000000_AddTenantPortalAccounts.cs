using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using BomaFiti.Data;

#nullable disable

namespace BomaFiti.Migrations;

[DbContext(typeof(BomaPlatformDbContext))]
[Migration("20261211000000_AddTenantPortalAccounts")]
public partial class AddTenantPortalAccounts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $boma_roles$
            DECLARE old_role_id text;
            DECLARE new_role_id text;
            BEGIN
                SELECT "Id" INTO old_role_id FROM "AspNetRoles" WHERE "NormalizedName" = 'COMPANYADMIN';
                SELECT "Id" INTO new_role_id FROM "AspNetRoles" WHERE "NormalizedName" = 'OWNER';
                IF old_role_id IS NOT NULL AND new_role_id IS NULL THEN
                    UPDATE "AspNetRoles" SET "Name" = 'Owner', "NormalizedName" = 'OWNER' WHERE "Id" = old_role_id;
                ELSIF old_role_id IS NOT NULL AND new_role_id IS NOT NULL THEN
                    INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
                    SELECT "UserId", new_role_id FROM "AspNetUserRoles" WHERE "RoleId" = old_role_id
                    ON CONFLICT ("UserId", "RoleId") DO NOTHING;
                    DELETE FROM "AspNetUserRoles" WHERE "RoleId" = old_role_id;
                    DELETE FROM "AspNetRoles" WHERE "Id" = old_role_id;
                END IF;

                old_role_id := NULL;
                new_role_id := NULL;
                SELECT "Id" INTO old_role_id FROM "AspNetRoles" WHERE "NormalizedName" = 'COMPANYUSER';
                SELECT "Id" INTO new_role_id FROM "AspNetRoles" WHERE "NormalizedName" = 'STAFF';
                IF old_role_id IS NOT NULL AND new_role_id IS NULL THEN
                    UPDATE "AspNetRoles" SET "Name" = 'Staff', "NormalizedName" = 'STAFF' WHERE "Id" = old_role_id;
                ELSIF old_role_id IS NOT NULL AND new_role_id IS NOT NULL THEN
                    INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
                    SELECT "UserId", new_role_id FROM "AspNetUserRoles" WHERE "RoleId" = old_role_id
                    ON CONFLICT ("UserId", "RoleId") DO NOTHING;
                    DELETE FROM "AspNetUserRoles" WHERE "RoleId" = old_role_id;
                    DELETE FROM "AspNetRoles" WHERE "Id" = old_role_id;
                END IF;
            END $boma_roles$;
            """);

        migrationBuilder.AddColumn<int>(
            name: "TenantId",
            table: "AspNetUsers",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_TenantId",
            table: "AspNetUsers",
            column: "TenantId",
            unique: true,
            filter: "\"TenantId\" IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "AspNetRoles" SET "Name" = 'CompanyAdmin', "NormalizedName" = 'COMPANYADMIN'
            WHERE "NormalizedName" = 'OWNER'
              AND NOT EXISTS (SELECT 1 FROM "AspNetRoles" WHERE "NormalizedName" = 'COMPANYADMIN');
            UPDATE "AspNetRoles" SET "Name" = 'CompanyUser', "NormalizedName" = 'COMPANYUSER'
            WHERE "NormalizedName" = 'STAFF'
              AND NOT EXISTS (SELECT 1 FROM "AspNetRoles" WHERE "NormalizedName" = 'COMPANYUSER');
            """);

        migrationBuilder.DropIndex(
            name: "IX_AspNetUsers_TenantId",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "TenantId",
            table: "AspNetUsers");
    }
}
