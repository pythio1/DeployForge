using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DeployForge.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261217203000_Sessions")]
public sealed class Sessions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE auth_tokens (
            id uuid PRIMARY KEY,
            owner_id uuid NOT NULL REFERENCES "Users"("Id") ON DELETE CASCADE,
            digest text UNIQUE NOT NULL,
            reset boolean NOT NULL,
            expires timestamptz NOT NULL
        );
        CREATE INDEX auth_owner ON auth_tokens(owner_id);
        CREATE INDEX auth_expiry ON auth_tokens(expires);
        ALTER TABLE "PipelineRunLogs" ALTER COLUMN "Message" SET STORAGE EXTERNAL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE auth_tokens;
        ALTER TABLE "PipelineRunLogs" ALTER COLUMN "Message" SET STORAGE EXTENDED;
        """);
}
