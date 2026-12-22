using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

/// <inheritdoc />
public partial class _20261221181002_AddPromptExperimentBatchAccounting : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "MaximumCostUsd",
            table: "Prompts_ExperimentSlots",
            type: "numeric",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RemoteJson",
            table: "Prompts_Experiments",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "MaximumCostUsd",
            table: "Prompts_ExperimentSlots");

        migrationBuilder.DropColumn(
            name: "RemoteJson",
            table: "Prompts_Experiments");
    }
}
