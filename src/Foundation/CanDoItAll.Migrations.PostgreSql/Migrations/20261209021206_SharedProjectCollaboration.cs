using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations
{
    public partial class SharedProjectCollaboration : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CrmHr_ProjectAssigneeNameGrants",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_ProjectAssigneeNameGrants", x => new { x.ProjectId, x.LifetimeId, x.AccountId, x.PartyId });
                    table.ForeignKey(
                        name: "FK_CrmHr_ProjectAssigneeNameGrants_CrmHr_Parties_PartyId",
                        column: x => x.PartyId,
                        principalTable: "CrmHr_Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_WorkspaceHosting",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    InstanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkspaceRoot = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_WorkspaceHosting", x => x.Id);
                    table.CheckConstraint("CK_WorkspaceHosting_Identity", "\"Id\" = 1 AND ((\"Mode\" = 0 AND \"InstanceId\" IS NULL AND \"ProfileId\" IS NULL AND \"WorkspaceRoot\" IS NULL)\nOR (\"Mode\" = 1 AND \"InstanceId\" IS NOT NULL AND \"ProfileId\" IS NOT NULL AND \"WorkspaceRoot\" IS NOT NULL))");
                });

            migrationBuilder.CreateTable(
                name: "Projects_Memberships",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_Memberships", x => new { x.ProjectId, x.LifetimeId, x.AccountId });
                    table.CheckConstraint("CK_ProjectMembership_Role", "\"Role\" BETWEEN 1 AND 3");
                    table.ForeignKey(
                        name: "FK_Projects_Memberships_Projects_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects_Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_SharedTransferInbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmitterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReceivedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Archive = table.Column<byte[]>(type: "bytea", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ReviewedUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewEvidence = table.Column<string>(type: "text", nullable: true),
                    Scan = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_SharedTransferInbox", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectAssigneeNameGrants_PartyId",
                table: "CrmHr_ProjectAssigneeNameGrants",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_Memberships_AccountId_ProjectId_LifetimeId",
                table: "Projects_Memberships",
                columns: new[] { "AccountId", "ProjectId", "LifetimeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_SharedTransferInbox_ExpiresUtc",
                table: "Workbench_SharedTransferInbox",
                column: "ExpiresUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_SharedTransferInbox_SubmitterId_Digest",
                table: "Workbench_SharedTransferInbox",
                columns: new[] { "SubmitterId", "Digest" },
                unique: true);
        }
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CrmHr_ProjectAssigneeNameGrants");

            migrationBuilder.DropTable(
                name: "Infrastructure_WorkspaceHosting");

            migrationBuilder.DropTable(
                name: "Projects_Memberships");

            migrationBuilder.DropTable(
                name: "Workbench_SharedTransferInbox");
        }
    }
}
