using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261231172347_ConversationContinuity : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) {
        migrationBuilder.CreateTable(
            name: "Collaboration_AgentActivities",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                AgentId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                MessageIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                RequestDigest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                Answer = table.Column<string>(type: "text", nullable: true),
                Tokens = table.Column<long>(type: "bigint", nullable: true),
                CostUsd = table.Column<decimal>(type: "numeric", nullable: true),
                Vote = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_AgentActivities", x => x.Id);
                table.ForeignKey(
                    name: "FK_Collaboration_AgentActivities_Collaboration_Memberships_Mem~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_AgentParticipants",
            columns: table => new {
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                AgentId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_AgentParticipants", x => new { x.MembershipId, x.AgentId });
                table.ForeignKey(
                    name: "FK_Collaboration_AgentParticipants_Collaboration_Memberships_M~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_AgentShares",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                ReaderMembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                AgentId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<Guid>(type: "uuid", nullable: false),
                FirstTurn = table.Column<int>(type: "integer", nullable: false),
                TurnCount = table.Column<int>(type: "integer", nullable: false),
                SharedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RevokedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_AgentShares", x => x.Id);
                table.CheckConstraint("CK_AgentShares_Scope", "\"OwnerMembershipId\" <> \"ReaderMembershipId\" AND \"FirstTurn\" >= 0 AND \"TurnCount\" BETWEEN 1 AND 10");
                table.ForeignKey(
                    name: "FK_Collaboration_AgentShares_Collaboration_Memberships_OwnerMe~",
                    column: x => x.OwnerMembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Collaboration_AgentShares_Collaboration_Memberships_ReaderM~",
                    column: x => x.ReaderMembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_ArchiveCopies",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                Revision = table.Column<Guid>(type: "uuid", nullable: false),
                Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                FormatVersion = table.Column<int>(type: "integer", nullable: false),
                MessageCount = table.Column<int>(type: "integer", nullable: false),
                StoredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RemovedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_ArchiveCopies", x => x.Id);
                table.CheckConstraint("CK_ArchiveCopies_Count", "\"MessageCount\" >= 0 AND \"FormatVersion\" > 0");
                table.ForeignKey(
                    name: "FK_Collaboration_ArchiveCopies_Collaboration_Memberships_Membe~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_ArchiveEvents",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                CopyId = table.Column<Guid>(type: "uuid", nullable: true),
                Action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Count = table.Column<int>(type: "integer", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_ArchiveEvents", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_ReviewReceipts",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Messages = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                Destination = table.Column<Guid>(type: "uuid", nullable: false),
                Lifetime = table.Column<Guid>(type: "uuid", nullable: true),
                RequestDigest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ResultId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_ReviewReceipts", x => x.Id);
                table.ForeignKey(
                    name: "FK_Collaboration_ReviewReceipts_Collaboration_Memberships_Memb~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_ArchiveEntries",
            columns: table => new {
                CopyId = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<long>(type: "bigint", nullable: false),
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                Author = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                Body = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: false),
                Tags = table.Column<string[]>(type: "text[]", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_ArchiveEntries", x => new { x.CopyId, x.Sequence });
                table.ForeignKey(
                    name: "FK_Collaboration_ArchiveEntries_Collaboration_ArchiveCopies_Co~",
                    column: x => x.CopyId,
                    principalTable: "Collaboration_ArchiveCopies",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_AgentActivities_MembershipId_BatchId_AgentId",
            table: "Collaboration_AgentActivities",
            columns: new[] { "MembershipId", "BatchId", "AgentId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_AgentActivities_MembershipId_CreatedAtUtc",
            table: "Collaboration_AgentActivities",
            columns: new[] { "MembershipId", "CreatedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_AgentShares_OwnerMembershipId_SharedAtUtc",
            table: "Collaboration_AgentShares",
            columns: new[] { "OwnerMembershipId", "SharedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_AgentShares_ReaderMembershipId_SharedAtUtc",
            table: "Collaboration_AgentShares",
            columns: new[] { "ReaderMembershipId", "SharedAtUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveCopies_MembershipId",
            table: "Collaboration_ArchiveCopies",
            column: "MembershipId");

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveCopies_UserId_MembershipId",
            table: "Collaboration_ArchiveCopies",
            columns: new[] { "UserId", "MembershipId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveCopies_UserId_StoredAtUtc_Id",
            table: "Collaboration_ArchiveCopies",
            columns: new[] { "UserId", "StoredAtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveEntries_CopyId_MessageId",
            table: "Collaboration_ArchiveEntries",
            columns: new[] { "CopyId", "MessageId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveEvents_UserId_CreatedAtUtc_Id",
            table: "Collaboration_ArchiveEvents",
            columns: new[] { "UserId", "CreatedAtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ArchiveEvents_UserId_OperationId",
            table: "Collaboration_ArchiveEvents",
            columns: new[] { "UserId", "OperationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_ReviewReceipts_MembershipId_CreatedAtUtc",
            table: "Collaboration_ReviewReceipts",
            columns: new[] { "MembershipId", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) {
        migrationBuilder.DropTable(
            name: "Collaboration_AgentActivities");

        migrationBuilder.DropTable(
            name: "Collaboration_AgentParticipants");

        migrationBuilder.DropTable(
            name: "Collaboration_AgentShares");

        migrationBuilder.DropTable(
            name: "Collaboration_ArchiveEntries");

        migrationBuilder.DropTable(
            name: "Collaboration_ArchiveEvents");

        migrationBuilder.DropTable(
            name: "Collaboration_ReviewReceipts");

        migrationBuilder.DropTable(
            name: "Collaboration_ArchiveCopies");
    }
}
