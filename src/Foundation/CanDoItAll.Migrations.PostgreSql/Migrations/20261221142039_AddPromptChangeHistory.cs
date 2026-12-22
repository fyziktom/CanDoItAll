using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261221142039_AddPromptChangeHistory : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) {
        migrationBuilder.CreateTable(
            name: "Prompts_Changes",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                SuiteOwner = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: true),
                ActorKind = table.Column<int>(type: "integer", nullable: false),
                ActorId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                ActorName = table.Column<string>(type: "text", nullable: true),
                PreviousDigest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Prompts_Changes", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Changes_SuiteOwner_AtUtc_Id",
            table: "Prompts_Changes",
            columns: new[] { "SuiteOwner", "AtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_Changes_SuiteOwner_TargetId_AtUtc_Id",
            table: "Prompts_Changes",
            columns: new[] { "SuiteOwner", "TargetId", "AtUtc", "Id" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) {
        migrationBuilder.DropTable(
            name: "Prompts_Changes");
    }
}
