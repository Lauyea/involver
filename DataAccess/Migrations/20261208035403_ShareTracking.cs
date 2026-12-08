using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class ShareTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WeeklyShareVisitors",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyShareVisitorsAnonymous",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WeeklyShares",
                table: "DailySiteStats",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "ShareEvents",
                columns: table => new
                {
                    ShareEventId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentType = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentId = table.Column<int>(type: "int", nullable: false),
                    VotingId = table.Column<int>(type: "int", nullable: true),
                    Method = table.Column<byte>(type: "tinyint", nullable: false),
                    IsMember = table.Column<bool>(type: "bit", nullable: false),
                    SharedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShareEvents", x => x.ShareEventId);
                });

            migrationBuilder.CreateTable(
                name: "ShareVisits",
                columns: table => new
                {
                    ShareVisitId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentType = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentId = table.Column<int>(type: "int", nullable: false),
                    VotingId = table.Column<int>(type: "int", nullable: true),
                    VisitorHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsMember = table.Column<bool>(type: "bit", nullable: false),
                    VisitedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShareVisits", x => x.ShareVisitId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShareEvents_SharedAt",
                table: "ShareEvents",
                column: "SharedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ShareVisits_VisitedAt",
                table: "ShareVisits",
                column: "VisitedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ShareVisits_VisitorHash_ContentType_ContentId",
                table: "ShareVisits",
                columns: new[] { "VisitorHash", "ContentType", "ContentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShareEvents");

            migrationBuilder.DropTable(
                name: "ShareVisits");

            migrationBuilder.DropColumn(
                name: "WeeklyShareVisitors",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyShareVisitorsAnonymous",
                table: "DailySiteStats");

            migrationBuilder.DropColumn(
                name: "WeeklyShares",
                table: "DailySiteStats");
        }
    }
}
