using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations
{
    public partial class ProjectMemberFileGrants : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Projects_MemberFileGrants",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BindingHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_MemberFileGrants", x => new { x.ProjectId, x.LifetimeId, x.AccountId, x.NodeId });
                    table.ForeignKey(
                        name: "FK_Projects_MemberFileGrants_Projects_Memberships_ProjectId_Li~",
                        columns: x => new { x.ProjectId, x.LifetimeId, x.AccountId },
                        principalTable: "Projects_Memberships",
                        principalColumns: new[] { "ProjectId", "LifetimeId", "AccountId" },
                        onDelete: ReferentialAction.Cascade);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Projects_MemberFileGrants");
        }
    }
}
