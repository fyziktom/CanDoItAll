using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261223125212_AddSharedProviderDispatch : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProviderHistory_DispatchBudgets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                Limit = table.Column<decimal>(type: "numeric", nullable: false),
                Spent = table.Column<decimal>(type: "numeric", nullable: false),
                Reserved = table.Column<decimal>(type: "numeric", nullable: false),
                Suspended = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderHistory_DispatchBudgets", x => x.Id);
                table.CheckConstraint("CK_ProviderDispatch_Budget", "(\"Limit\" >= 0 AND \"Spent\" >= 0 AND \"Reserved\" >= 0)");
            });

        migrationBuilder.CreateTable(
            name: "ProviderHistory_DispatchResources",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConfigurationHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                Capacity = table.Column<int>(type: "integer", nullable: false),
                PerAccount = table.Column<int>(type: "integer", nullable: false),
                BudgetId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderHistory_DispatchResources", x => x.Id);
                table.CheckConstraint("CK_ProviderDispatch_Capacity", "(\"Capacity\" > 0 AND \"PerAccount\" BETWEEN 0 AND \"Capacity\")");
                table.ForeignKey(
                    name: "FK_ProviderHistory_DispatchResources_ProviderHistory_DispatchB~",
                    column: x => x.BudgetId,
                    principalTable: "ProviderHistory_DispatchBudgets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProviderHistory_DispatchTransfers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                HostId = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: true),
                Background = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ReleasedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                State = table.Column<int>(type: "integer", nullable: false),
                Reserved = table.Column<decimal>(type: "numeric", nullable: false),
                Amount = table.Column<decimal>(type: "numeric", nullable: true),
                Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                ReportedTotal = table.Column<decimal>(type: "numeric", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderHistory_DispatchTransfers", x => x.Id);
                table.CheckConstraint("CK_ProviderDispatch_Amount", "(\"Reserved\" >= 0 AND (\"Amount\" IS NULL OR \"Amount\" >= 0))");
                table.ForeignKey(
                    name: "FK_ProviderHistory_DispatchTransfers_ProviderHistory_DispatchR~",
                    column: x => x.ResourceId,
                    principalTable: "ProviderHistory_DispatchResources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ProviderHistory_DispatchAttempts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TransferId = table.Column<Guid>(type: "uuid", nullable: false),
                Ceiling = table.Column<decimal>(type: "numeric", nullable: false),
                TariffHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Amount = table.Column<decimal>(type: "numeric", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderHistory_DispatchAttempts", x => x.Id);
                table.CheckConstraint("CK_ProviderDispatch_Attempt", "(\"Ceiling\" >= 0 AND (\"Amount\" IS NULL OR \"Amount\" >= 0))");
                table.ForeignKey(
                    name: "FK_ProviderHistory_DispatchAttempts_ProviderHistory_DispatchTr~",
                    column: x => x.TransferId,
                    principalTable: "ProviderHistory_DispatchTransfers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ProviderHistory_DispatchAttempts_TransferId",
            table: "ProviderHistory_DispatchAttempts",
            column: "TransferId");

        migrationBuilder.CreateIndex(
            name: "IX_ProviderHistory_DispatchResources_BudgetId",
            table: "ProviderHistory_DispatchResources",
            column: "BudgetId");

        migrationBuilder.CreateIndex(
            name: "IX_ProviderHistory_DispatchTransfers_ResourceId_AccountId",
            table: "ProviderHistory_DispatchTransfers",
            columns: new[] { "ResourceId", "AccountId" },
            filter: "\"ReleasedAtUtc\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_ProviderHistory_DispatchTransfers_State_CreatedAtUtc",
            table: "ProviderHistory_DispatchTransfers",
            columns: new[] { "State", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProviderHistory_DispatchAttempts");

        migrationBuilder.DropTable(
            name: "ProviderHistory_DispatchTransfers");

        migrationBuilder.DropTable(
            name: "ProviderHistory_DispatchResources");

        migrationBuilder.DropTable(
            name: "ProviderHistory_DispatchBudgets");
    }
}
