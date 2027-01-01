using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261231151719_PageCollaborationHistory : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) {
        migrationBuilder.AddColumn<long>(
            name: "LastSequence",
            table: "Collaboration_Threads",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<long>(
            name: "Sequence",
            table: "Collaboration_Messages",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.Sql("""
            WITH ordered AS (
                SELECT "Id", row_number() OVER (PARTITION BY "ThreadId" ORDER BY "CreatedAtUtc", "Id") AS position
                FROM "Collaboration_Messages"
            )
            UPDATE "Collaboration_Messages" AS message
            SET "Sequence" = ordered.position
            FROM ordered
            WHERE message."Id" = ordered."Id";

            UPDATE "Collaboration_Threads" AS thread
            SET "LastSequence" = history.tail
            FROM (
                SELECT "ThreadId", max("Sequence") AS tail
                FROM "Collaboration_Messages"
                GROUP BY "ThreadId"
            ) AS history
            WHERE thread."Id" = history."ThreadId";

            ALTER TABLE "Collaboration_Messages" ALTER COLUMN "Sequence" DROP DEFAULT;
            ALTER TABLE "Collaboration_Threads" ALTER COLUMN "LastSequence" DROP DEFAULT;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_Messages_ThreadId_Sequence",
            table: "Collaboration_Messages",
            columns: new[] { "ThreadId", "Sequence" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Collaboration_Messages_Sequence",
            table: "Collaboration_Messages",
            sql: "\"Sequence\" > 0");
    }

    protected override void Down(MigrationBuilder migrationBuilder) {
        migrationBuilder.DropIndex(
            name: "IX_Collaboration_Messages_ThreadId_Sequence",
            table: "Collaboration_Messages");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Collaboration_Messages_Sequence",
            table: "Collaboration_Messages");

        migrationBuilder.DropColumn(
            name: "LastSequence",
            table: "Collaboration_Threads");

        migrationBuilder.DropColumn(
            name: "Sequence",
            table: "Collaboration_Messages");
    }
}
