using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261223223833_PreserveInferenceAdmissionsAndReceipts : Migration
{

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Reconciliation",
            table: "ProviderHistory_DispatchAttempts",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Prompts_InferenceAdmissions",
            columns: table => new
            {
                RequestKey = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerKey = table.Column<Guid>(type: "uuid", nullable: false),
                Channel = table.Column<int>(type: "integer", nullable: false),
                Fingerprint = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                PolicyRevision = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Prompts_InferenceAdmissions", x => new { x.RequestKey, x.OwnerKey, x.Channel });
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProviderHistory_DispatchAttempts_Id",
            table: "ProviderHistory_DispatchAttempts",
            column: "Id",
            filter: "\"Reconciliation\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_InferenceAdmissions_OperationId",
            table: "Prompts_InferenceAdmissions",
            column: "OperationId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Prompts_InferenceAdmissions_Status_CreatedAtUtc",
            table: "Prompts_InferenceAdmissions",
            columns: new[] { "Status", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Prompts_InferenceAdmissions");

        migrationBuilder.DropIndex(
            name: "IX_ProviderHistory_DispatchAttempts_Id",
            table: "ProviderHistory_DispatchAttempts");

        migrationBuilder.DropColumn(
            name: "Reconciliation",
            table: "ProviderHistory_DispatchAttempts");
    }
}
