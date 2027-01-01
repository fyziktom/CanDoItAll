using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class PrivateConversationReadGrants : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SourceMembershipId",
            table: "Collaboration_StartReceipts",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "SourceThrough",
            table: "Collaboration_StartReceipts",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IncludeHistory",
            table: "Collaboration_Memberships",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "Collaboration_ThreadShares",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipientId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipientName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                Through = table.Column<long>(type: "bigint", nullable: false),
                Follow = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RevokedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FirstOpenedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collaboration_ThreadShares", x => x.Id);
                table.CheckConstraint("CK_ThreadShares_Validity", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"Through\" >= 0");
                table.ForeignKey(
                    name: "FK_Collaboration_ThreadShares_Collaboration_Memberships_Member~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ThreadShares_MembershipId_CreatedAtUtc_Id",
            table: "Collaboration_ThreadShares",
            columns: new[] { "MembershipId", "CreatedAtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ThreadShares_RecipientId_ExpiresAtUtc",
            table: "Collaboration_ThreadShares",
            columns: new[] { "RecipientId", "ExpiresAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Collaboration_ThreadShares");

        migrationBuilder.DropColumn(
            name: "SourceMembershipId",
            table: "Collaboration_StartReceipts");

        migrationBuilder.DropColumn(
            name: "SourceThrough",
            table: "Collaboration_StartReceipts");

        migrationBuilder.DropColumn(
            name: "IncludeHistory",
            table: "Collaboration_Memberships");
    }
}
