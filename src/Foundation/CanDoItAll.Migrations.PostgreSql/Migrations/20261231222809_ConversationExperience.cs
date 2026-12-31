using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class ConversationExperience : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DetailsHash",
            table: "Collaboration_TaskReceipts",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Collaboration_Attachments",
            columns: table => new
            {
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Thumbnail = table.Column<byte[]>(type: "bytea", nullable: true),
                Content = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collaboration_Attachments", x => x.MessageId);
                table.CheckConstraint("CK_Attachments_Length", "octet_length(\"Content\") BETWEEN 1 AND 8388608");
                table.ForeignKey(
                    name: "FK_Collaboration_Attachments_Collaboration_PrivateMessages_Mes~",
                    column: x => x.MessageId,
                    principalTable: "Collaboration_PrivateMessages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_VoicePreferences",
            columns: table => new
            {
                ListenerId = table.Column<Guid>(type: "uuid", nullable: false),
                SpeakerId = table.Column<Guid>(type: "uuid", nullable: false),
                VoiceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collaboration_VoicePreferences", x => new { x.ListenerId, x.SpeakerId });
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Collaboration_Attachments");

        migrationBuilder.DropTable(
            name: "Collaboration_VoicePreferences");

        migrationBuilder.DropColumn(
            name: "DetailsHash",
            table: "Collaboration_TaskReceipts");
    }
}
