using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

/// <inheritdoc />
public partial class _20261221150042_AddPromptPoliciesAndExperiments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Prompts_Classifiers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Publisher = table.Column<string>(type: "text", nullable: false),
                SourceDigest = table.Column<string>(type: "text", nullable: false),
                Model = table.Column<string>(type: "text", nullable: false),
                Report = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_Classifiers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Prompts_Experiments",
            columns: table => new
            {
                OwnerKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RunId = table.Column<Guid>(type: "uuid", nullable: false),
                SuiteId = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PlanJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_Experiments", x => new { x.OwnerKey, x.RunId });
                table.ForeignKey(
                    name: "FK_Prompts_Experiments_Prompts_TestSuiteVersions_OwnerKey_Suit~",
                    columns: x => new { x.OwnerKey, x.SuiteId, x.Version },
                    principalTable: "Prompts_TestSuiteVersions",
                    principalColumns: new[] { "OwnerKey", "SuiteId", "Version" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Prompts_Inspections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false),
                Observation = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_Inspections", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Prompts_PolicyRevisions",
            columns: table => new
            {
                Revision = table.Column<int>(type: "integer", nullable: false),
                Definition = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_PolicyRevisions", x => x.Revision);
            });

        migrationBuilder.CreateTable(
            name: "Prompts_ExperimentSlots",
            columns: table => new
            {
                OwnerKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                RunId = table.Column<Guid>(type: "uuid", nullable: false),
                CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                Candidate = table.Column<int>(type: "integer", nullable: false),
                Repeat = table.Column<int>(type: "integer", nullable: false),
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<int>(type: "integer", nullable: false),
                StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DurationMilliseconds = table.Column<long>(type: "bigint", nullable: true),
                ResponseJson = table.Column<string>(type: "text", nullable: true),
                Review = table.Column<int>(type: "integer", nullable: true),
                Revision = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_ExperimentSlots", x => new { x.OwnerKey, x.RunId, x.CaseId, x.Candidate, x.Repeat });
                table.ForeignKey(
                    name: "FK_Prompts_ExperimentSlots_Prompts_Experiments_OwnerKey_RunId",
                    columns: x => new { x.OwnerKey, x.RunId },
                    principalTable: "Prompts_Experiments",
                    principalColumns: new[] { "OwnerKey", "RunId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Classifiers_AtUtc",
            table: "Prompts_Classifiers",
            column: "AtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Experiments_OwnerKey_SuiteId_Version_CreatedAtUtc",
            table: "Prompts_Experiments",
            columns: new[] { "OwnerKey", "SuiteId", "Version", "CreatedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_ExperimentSlots_OperationId",
            table: "Prompts_ExperimentSlots",
            column: "OperationId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_ExperimentSlots_OwnerKey_RunId_State",
            table: "Prompts_ExperimentSlots",
            columns: new[] { "OwnerKey", "RunId", "State" });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Inspections_AtUtc_Id",
            table: "Prompts_Inspections",
            columns: new[] { "AtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Inspections_Revision_AtUtc",
            table: "Prompts_Inspections",
            columns: new[] { "Revision", "AtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Prompts_Classifiers");

        migrationBuilder.DropTable(
            name: "Prompts_ExperimentSlots");

        migrationBuilder.DropTable(
            name: "Prompts_Inspections");

        migrationBuilder.DropTable(
            name: "Prompts_PolicyRevisions");

        migrationBuilder.DropTable(
            name: "Prompts_Experiments");
    }
}
