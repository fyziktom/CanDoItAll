using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261222231505_AddSimpleChatPromptClaims : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PromptInspectionId",
            table: "LlmChats_Operations",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PromptPolicyRevision",
            table: "LlmChats_Operations",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "RequiresPublication",
            table: "LlmChats_Operations",
            type: "boolean",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "LlmChats_PromptClaims",
            columns: table => new
            {
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                ClaimId = table.Column<Guid>(type: "uuid", nullable: false),
                ExpectedTranscriptRevision = table.Column<long>(type: "bigint", nullable: false),
                RequestFingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                AuthorityFingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                PolicyRevision = table.Column<int>(type: "integer", nullable: true),
                InspectionId = table.Column<Guid>(type: "uuid", nullable: true),
                Verdict = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LlmChats_PromptClaims", x => x.OperationId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LlmChats_PromptClaims_Status_CreatedAtUtc",
            table: "LlmChats_PromptClaims",
            columns: new[] { "Status", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LlmChats_PromptClaims");

        migrationBuilder.DropColumn(
            name: "PromptInspectionId",
            table: "LlmChats_Operations");

        migrationBuilder.DropColumn(
            name: "PromptPolicyRevision",
            table: "LlmChats_Operations");

        migrationBuilder.DropColumn(
            name: "RequiresPublication",
            table: "LlmChats_Operations");
    }
}
