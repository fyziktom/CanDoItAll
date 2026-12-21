using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

/// <inheritdoc />
public partial class _20261221200421_AddSimpleChatDecisionSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DecisionProtocol",
            table: "LlmChats_DefinitionRevisions",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "DecisionThreshold",
            table: "LlmChats_DefinitionRevisions",
            type: "double precision",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DecisionProtocol",
            table: "LlmChats_DefinitionRevisions");

        migrationBuilder.DropColumn(
            name: "DecisionThreshold",
            table: "LlmChats_DefinitionRevisions");
    }
}
