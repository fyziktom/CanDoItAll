using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations
{
    public partial class AddSimpleChatConversationOwner : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerAccountId",
                table: "LlmChats_Conversations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Conversations_OwnerAccountId_UpdatedAtUtc_Id",
                table: "LlmChats_Conversations",
                columns: new[] { "OwnerAccountId", "UpdatedAtUtc", "Id" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LlmChats_Conversations_OwnerAccountId_UpdatedAtUtc_Id",
                table: "LlmChats_Conversations");

            migrationBuilder.DropColumn(
                name: "OwnerAccountId",
                table: "LlmChats_Conversations");
        }
    }
}
