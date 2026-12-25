using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261225040624_UnifiedProviderServices : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "V2ConfigurationJson",
            table: "Workspace_SharedProviderImports",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "V2ConfigurationJson",
            table: "Workspace_ProviderSharePublications",
            type: "text",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "V2ConfigurationJson",
            table: "Workspace_SharedProviderImports");

        migrationBuilder.DropColumn(
            name: "V2ConfigurationJson",
            table: "Workspace_ProviderSharePublications");
    }
}
