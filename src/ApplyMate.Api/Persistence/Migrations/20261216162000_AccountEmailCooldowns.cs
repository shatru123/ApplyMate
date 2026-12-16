using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApplyMate.Api.Data.Migrations;

public partial class AccountEmailCooldowns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "LastVerificationEmailRequestedAtUtc" timestamp with time zone NULL;
            ALTER TABLE "UserAccounts"
                ADD COLUMN IF NOT EXISTS "LastPasswordResetEmailRequestedAtUtc" timestamp with time zone NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "LastVerificationEmailRequestedAtUtc";
            ALTER TABLE "UserAccounts" DROP COLUMN IF EXISTS "LastPasswordResetEmailRequestedAtUtc";
            """);
    }
}
