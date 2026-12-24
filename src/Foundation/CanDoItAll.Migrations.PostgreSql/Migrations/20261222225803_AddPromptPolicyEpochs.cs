using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261222225803_AddPromptPolicyEpochs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DraftDigest",
            table: "Prompts_PolicyRevisions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "PublicationId",
            table: "Prompts_PolicyRevisions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Prompts_Effects",
            columns: table => new
            {
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                Stage = table.Column<int>(type: "integer", nullable: false),
                InspectionId = table.Column<Guid>(type: "uuid", nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Channel = table.Column<int>(type: "integer", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Outcome = table.Column<int>(type: "integer", nullable: true),
                InputTokens = table.Column<int>(type: "integer", nullable: true),
                CachedInputTokens = table.Column<int>(type: "integer", nullable: true),
                OutputTokens = table.Column<int>(type: "integer", nullable: true),
                EstimatedCost = table.Column<decimal>(type: "numeric", nullable: true),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_Effects", x => new { x.OperationId, x.Stage });
            });

        migrationBuilder.CreateTable(
            name: "Prompts_PolicyAuthority",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                DatasetId = table.Column<Guid>(type: "uuid", nullable: false),
                Protocol = table.Column<int>(type: "integer", nullable: false),
                Epoch = table.Column<long>(type: "bigint", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                TransitionId = table.Column<Guid>(type: "uuid", nullable: true),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: true),
                DraftDigest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DeadlineUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_PolicyAuthority", x => x.Id);
            });

        migrationBuilder.Sql("""
            INSERT INTO "Prompts_PolicyAuthority" ("Id", "DatasetId", "Protocol", "Epoch", "Revision")
            SELECT 1, gen_random_uuid(), 1, 0, COALESCE(MAX("Revision"), 0)
            FROM "Prompts_PolicyRevisions";
            """);

        migrationBuilder.CreateTable(
            name: "Prompts_PolicyHosts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DatasetId = table.Column<Guid>(type: "uuid", nullable: false),
                Protocol = table.Column<int>(type: "integer", nullable: false),
                Epoch = table.Column<long>(type: "bigint", nullable: false),
                Renewal = table.Column<long>(type: "bigint", nullable: false),
                ValidUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ClosedForTransition = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_PolicyHosts", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_PolicyRevisions_PublicationId",
            table: "Prompts_PolicyRevisions",
            column: "PublicationId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Effects_InspectionId_AtUtc",
            table: "Prompts_Effects",
            columns: new[] { "InspectionId", "AtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Prompts_Effects");

        migrationBuilder.DropTable(
            name: "Prompts_PolicyAuthority");

        migrationBuilder.DropTable(
            name: "Prompts_PolicyHosts");

        migrationBuilder.DropIndex(
            name: "IX_Prompts_PolicyRevisions_PublicationId",
            table: "Prompts_PolicyRevisions");

        migrationBuilder.DropColumn(
            name: "DraftDigest",
            table: "Prompts_PolicyRevisions");

        migrationBuilder.DropColumn(
            name: "PublicationId",
            table: "Prompts_PolicyRevisions");
    }
}
