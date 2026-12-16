using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApplyMate.Api.Data.Migrations;

public partial class AccountAuthenticatorMfa : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaSecretProtected" character varying(2000) NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaPendingSecretProtected" character varying(2000) NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaPendingExpiresAtUtc" timestamp with time zone NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaEnabledAtUtc" timestamp with time zone NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaSessionVersion" integer NOT NULL DEFAULT 0;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaLastAcceptedTotpStep" bigint NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaRecoveryCodeHashesJson" character varying(2000) NOT NULL DEFAULT '[]';
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaFailedAttempts" integer NOT NULL DEFAULT 0;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "MfaLockedUntilUtc" timestamp with time zone NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaSecretProtected";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaPendingSecretProtected";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaPendingExpiresAtUtc";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaEnabledAtUtc";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaSessionVersion";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaLastAcceptedTotpStep";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaRecoveryCodeHashesJson";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaFailedAttempts";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "MfaLockedUntilUtc";
            """);
    }
}
