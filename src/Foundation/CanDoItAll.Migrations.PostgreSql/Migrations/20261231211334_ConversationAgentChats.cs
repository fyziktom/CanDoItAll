using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261231211334_ConversationAgentChats : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid[]>(
            name: "AgentIds",
            table: "Collaboration_StartReceipts",
            type: "uuid[]",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "AgentId",
            table: "Collaboration_PrivateMessages",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Collaboration_ChatAgents",
            columns: table => new
            {
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                AgentId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collaboration_ChatAgents", x => new { x.MembershipId, x.AgentId });
                table.ForeignKey(
                    name: "FK_Collaboration_ChatAgents_Collaboration_Memberships_Membersh~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Collaboration_ChatAgents");

        migrationBuilder.DropColumn(
            name: "AgentIds",
            table: "Collaboration_StartReceipts");

        migrationBuilder.DropColumn(
            name: "AgentId",
            table: "Collaboration_PrivateMessages");
    }
}
