using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations {
    public partial class SharedTransferInvitations : Migration {
        protected override void Up(MigrationBuilder migrationBuilder) {
            migrationBuilder.DropIndex(
                name: "IX_Workbench_SharedTransferInbox_SubmitterId_Digest",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ReceivedUtc",
                table: "Workbench_SharedTransferInbox",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "IssuedUtc",
                table: "Workbench_SharedTransferInbox",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IssuerId",
                table: "Workbench_SharedTransferInbox",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IssuerName",
                table: "Workbench_SharedTransferInbox",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "IssuerRevision",
                table: "Workbench_SharedTransferInbox",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecipientName",
                table: "Workbench_SharedTransferInbox",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RecipientRevision",
                table: "Workbench_SharedTransferInbox",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TicketKind",
                table: "Workbench_SharedTransferInbox",
                type: "integer",
                nullable: true);

            // Unsolicited legacy submissions cannot acquire a ticket or initiate further effects after upgrade.
            migrationBuilder.Sql("""
                UPDATE "Workbench_SharedTransferInbox" SET "State" = 10
                WHERE "TicketKind" IS NULL AND "State" IN (1, 2, 4)
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_SharedTransferInbox_SubmitterId_Digest",
                table: "Workbench_SharedTransferInbox",
                columns: new[] { "SubmitterId", "Digest" });
        }

        protected override void Down(MigrationBuilder migrationBuilder) {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Workbench_SharedTransferInbox" WHERE "TicketKind" IS NOT NULL OR "State" = 10) THEN
                        RAISE EXCEPTION 'Restore the pre-ticket backup to roll back an inbox containing ticket history.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Workbench_SharedTransferInbox_SubmitterId_Digest",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "IssuedUtc",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "IssuerId",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "IssuerName",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "IssuerRevision",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "RecipientName",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "RecipientRevision",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.DropColumn(
                name: "TicketKind",
                table: "Workbench_SharedTransferInbox");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "ReceivedUtc",
                table: "Workbench_SharedTransferInbox",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_SharedTransferInbox_SubmitterId_Digest",
                table: "Workbench_SharedTransferInbox",
                columns: new[] { "SubmitterId", "Digest" },
                unique: true);
        }
    }
}
