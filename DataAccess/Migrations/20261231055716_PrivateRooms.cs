using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class PrivateRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "CommentPolicy",
                table: "Novels",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<byte>(
                name: "Visibility",
                table: "Novels",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.CreateTable(
                name: "NovelInvites",
                columns: table => new
                {
                    NovelId = table.Column<int>(type: "int", nullable: false),
                    Token = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NovelInvites", x => x.NovelId);
                    table.ForeignKey(
                        name: "FK_NovelInvites_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NovelMembers",
                columns: table => new
                {
                    NovelMemberId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NovelId = table.Column<int>(type: "int", nullable: false),
                    ProfileId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NovelMembers", x => x.NovelMemberId);
                    table.ForeignKey(
                        name: "FK_NovelMembers_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NovelMembers_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "ProfileID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_NovelInvites_Token",
                table: "NovelInvites",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NovelMembers_NovelId_ProfileId",
                table: "NovelMembers",
                columns: new[] { "NovelId", "ProfileId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NovelMembers_ProfileId",
                table: "NovelMembers",
                column: "ProfileId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NovelInvites");

            migrationBuilder.DropTable(
                name: "NovelMembers");

            migrationBuilder.DropColumn(
                name: "CommentPolicy",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "Visibility",
                table: "Novels");
        }
    }
}
