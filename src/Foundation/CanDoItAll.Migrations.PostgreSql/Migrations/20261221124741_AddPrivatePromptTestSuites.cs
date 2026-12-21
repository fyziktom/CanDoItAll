using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261221124741_AddPrivatePromptTestSuites : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) {
        migrationBuilder.CreateTable(
            name: "Prompts_TestSuites",
            columns: table => new {
                OwnerKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SuiteId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                LatestVersion = table.Column<int>(type: "integer", nullable: false),
                HasUnpublishedChanges = table.Column<bool>(type: "boolean", nullable: false),
                CaseCount = table.Column<int>(type: "integer", nullable: false),
                DraftJson = table.Column<string>(type: "text", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Prompts_TestSuites", x => new { x.OwnerKey, x.SuiteId });
            });

        migrationBuilder.CreateTable(
            name: "Prompts_TestSuiteVersions",
            columns: table => new {
                OwnerKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                SuiteId = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                ContentJson = table.Column<string>(type: "text", nullable: false),
                PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Prompts_TestSuiteVersions", x => new { x.OwnerKey, x.SuiteId, x.Version });
                table.ForeignKey(
                    name: "FK_Prompts_TestSuiteVersions_Prompts_TestSuites_OwnerKey_Suite~",
                    columns: x => new { x.OwnerKey, x.SuiteId },
                    principalTable: "Prompts_TestSuites",
                    principalColumns: new[] { "OwnerKey", "SuiteId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_TestSuites_OwnerKey_UpdatedAtUtc_SuiteId",
            table: "Prompts_TestSuites",
            columns: new[] { "OwnerKey", "UpdatedAtUtc", "SuiteId" },
            descending: new[] { false, true, false });
    }

    protected override void Down(MigrationBuilder migrationBuilder) {
        migrationBuilder.DropTable(
            name: "Prompts_TestSuiteVersions");

        migrationBuilder.DropTable(
            name: "Prompts_TestSuites");
    }
}
