using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations;

public partial class _20261231160557_PrivateConversations : Migration {
    protected override void Up(MigrationBuilder migrationBuilder) {
        migrationBuilder.CreateTable(
            name: "Collaboration_Conversations",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                DirectFirst = table.Column<Guid>(type: "uuid", nullable: true),
                DirectSecond = table.Column<Guid>(type: "uuid", nullable: true),
                LastSequence = table.Column<long>(type: "bigint", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_Conversations", x => x.Id);
                table.CheckConstraint("CK_Conversations_Pair", "(\"Kind\" = 'Group' AND \"DirectFirst\" IS NULL AND \"DirectSecond\" IS NULL) OR\n(\"Kind\" = 'Direct' AND \"DirectFirst\" IS NOT NULL AND \"DirectSecond\" IS NOT NULL AND \"DirectFirst\" < \"DirectSecond\")");
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_Memberships",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                DisplayName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                InvitedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                EndedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                JoinedAfter = table.Column<long>(type: "bigint", nullable: false),
                LastRead = table.Column<long>(type: "bigint", nullable: false),
                Archived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_Memberships", x => x.Id);
                table.CheckConstraint("CK_Memberships_Read", "\"LastRead\" >= \"JoinedAfter\" AND \"JoinedAfter\" >= 0");
                table.ForeignKey(
                    name: "FK_Collaboration_Memberships_Collaboration_Conversations_Conve~",
                    column: x => x.ConversationId,
                    principalTable: "Collaboration_Conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_StartReceipts",
            columns: table => new {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                SubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                Recipients = table.Column<Guid[]>(type: "uuid[]", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_StartReceipts", x => new { x.UserId, x.SubmissionId });
                table.ForeignKey(
                    name: "FK_Collaboration_StartReceipts_Collaboration_Conversations_Con~",
                    column: x => x.ConversationId,
                    principalTable: "Collaboration_Conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_PrivateMessages",
            columns: table => new {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<long>(type: "bigint", nullable: false),
                AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                AuthorName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                SubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                Body = table.Column<string>(type: "character varying(16000)", maxLength: 16000, nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                TargetKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                TargetId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_PrivateMessages", x => x.Id);
                table.CheckConstraint("CK_PrivateMessages_Sequence", "\"Sequence\" > 0");
                table.CheckConstraint("CK_PrivateMessages_Target", "(\"TargetKind\" IS NULL AND \"TargetId\" IS NULL AND \"TargetProjectId\" IS NULL AND \"TargetLifetimeId\" IS NULL) OR\n(\"TargetKind\" IS NOT NULL AND \"TargetId\" IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_Collaboration_PrivateMessages_Collaboration_Conversations_C~",
                    column: x => x.ConversationId,
                    principalTable: "Collaboration_Conversations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Collaboration_PrivateMessages_Collaboration_Memberships_Mem~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_TaskReceipts",
            columns: table => new {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                StartUtcTicks = table.Column<long>(type: "bigint", nullable: false),
                DurationTicks = table.Column<long>(type: "bigint", nullable: false),
                TaskNodeId = table.Column<string>(type: "text", nullable: true),
                LinkSubmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                LinkMessageId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_TaskReceipts", x => new { x.UserId, x.OperationId });
                table.ForeignKey(
                    name: "FK_Collaboration_TaskReceipts_Collaboration_Memberships_Member~",
                    column: x => x.MembershipId,
                    principalTable: "Collaboration_Memberships",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Collaboration_PrivateTags",
            columns: table => new {
                MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                Label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                AddedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table => {
                table.PrimaryKey("PK_Collaboration_PrivateTags", x => new { x.MessageId, x.Key });
                table.ForeignKey(
                    name: "FK_Collaboration_PrivateTags_Collaboration_PrivateMessages_Mes~",
                    column: x => x.MessageId,
                    principalTable: "Collaboration_PrivateMessages",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_Conversations_DirectFirst_DirectSecond",
            table: "Collaboration_Conversations",
            columns: new[] { "DirectFirst", "DirectSecond" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_Conversations_UpdatedAtUtc_Id",
            table: "Collaboration_Conversations",
            columns: new[] { "UpdatedAtUtc", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_Memberships_ConversationId_UserId",
            table: "Collaboration_Memberships",
            columns: new[] { "ConversationId", "UserId" },
            unique: true,
            filter: "\"EndedAtUtc\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_Memberships_UserId_State_Archived",
            table: "Collaboration_Memberships",
            columns: new[] { "UserId", "State", "Archived" },
            filter: "\"EndedAtUtc\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_PrivateMessages_AuthorId_SubmissionId",
            table: "Collaboration_PrivateMessages",
            columns: new[] { "AuthorId", "SubmissionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_PrivateMessages_ConversationId_Sequence",
            table: "Collaboration_PrivateMessages",
            columns: new[] { "ConversationId", "Sequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_PrivateMessages_MembershipId",
            table: "Collaboration_PrivateMessages",
            column: "MembershipId");

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_PrivateTags_Key_MessageId",
            table: "Collaboration_PrivateTags",
            columns: new[] { "Key", "MessageId" });

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_StartReceipts_ConversationId",
            table: "Collaboration_StartReceipts",
            column: "ConversationId");

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_TaskReceipts_LinkSubmissionId",
            table: "Collaboration_TaskReceipts",
            column: "LinkSubmissionId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Collaboration_TaskReceipts_MembershipId",
            table: "Collaboration_TaskReceipts",
            column: "MembershipId");
    }

    protected override void Down(MigrationBuilder migrationBuilder) {
        migrationBuilder.DropTable(
            name: "Collaboration_PrivateTags");

        migrationBuilder.DropTable(
            name: "Collaboration_StartReceipts");

        migrationBuilder.DropTable(
            name: "Collaboration_TaskReceipts");

        migrationBuilder.DropTable(
            name: "Collaboration_PrivateMessages");

        migrationBuilder.DropTable(
            name: "Collaboration_Memberships");

        migrationBuilder.DropTable(
            name: "Collaboration_Conversations");
    }
}
