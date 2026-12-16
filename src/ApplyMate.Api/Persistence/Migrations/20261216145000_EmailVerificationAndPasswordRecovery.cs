using ApplyMate.Api;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApplyMate.Api.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261216145000_EmailVerificationAndPasswordRecovery")]
public partial class EmailVerificationAndPasswordRecovery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS "Workspaces" (
                "Id" uuid NOT NULL,
                "Name" character varying(200) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_Workspaces" PRIMARY KEY ("Id")
            );

            CREATE TABLE IF NOT EXISTS "UserAccounts" (
                "Id" uuid NOT NULL,
                "WorkspaceId" uuid NOT NULL,
                "Email" character varying(254) NOT NULL,
                "NormalizedEmail" character varying(254) NOT NULL,
                "PasswordHash" character varying(500) NOT NULL,
                "ExtensionApiKeyHash" character varying(64) NULL,
                "EmailVerifiedAtUtc" timestamp with time zone NULL,
                "EmailVerificationTokenHash" character varying(64) NULL,
                "EmailVerificationExpiresAtUtc" timestamp with time zone NULL,
                "PasswordResetTokenHash" character varying(64) NULL,
                "PasswordResetExpiresAtUtc" timestamp with time zone NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "LastLoginAtUtc" timestamp with time zone NULL,
                CONSTRAINT "PK_UserAccounts" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_UserAccounts_Workspaces_WorkspaceId"
                    FOREIGN KEY ("WorkspaceId") REFERENCES "Workspaces" ("Id") ON DELETE CASCADE
            );

            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "EmailVerifiedAtUtc" timestamp with time zone NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "EmailVerificationTokenHash" character varying(64) NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "EmailVerificationExpiresAtUtc" timestamp with time zone NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "PasswordResetTokenHash" character varying(64) NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "PasswordResetExpiresAtUtc" timestamp with time zone NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserAccounts_NormalizedEmail"
                ON "UserAccounts" ("NormalizedEmail");
            CREATE INDEX IF NOT EXISTS "IX_UserAccounts_WorkspaceId"
                ON "UserAccounts" ("WorkspaceId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserAccounts_EmailVerificationTokenHash"
                ON "UserAccounts" ("EmailVerificationTokenHash")
                WHERE "EmailVerificationTokenHash" IS NOT NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserAccounts_PasswordResetTokenHash"
                ON "UserAccounts" ("PasswordResetTokenHash")
                WHERE "PasswordResetTokenHash" IS NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX IF EXISTS "IX_UserAccounts_EmailVerificationTokenHash";
            DROP INDEX IF EXISTS "IX_UserAccounts_PasswordResetTokenHash";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "EmailVerifiedAtUtc";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "EmailVerificationTokenHash";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "EmailVerificationExpiresAtUtc";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "PasswordResetTokenHash";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "PasswordResetExpiresAtUtc";
            """);
    }
}
