using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class CharacterRecruitments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CharacterCardFieldsJson",
                table: "Series",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CharacterCardUpdatedAt",
                table: "Series",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CharacterRecruitments",
                columns: table => new
                {
                    CharacterRecruitmentId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NovelId = table.Column<int>(type: "int", nullable: false),
                    Needs = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Constraints = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CharacterRecruitments", x => x.CharacterRecruitmentId);
                    table.ForeignKey(
                        name: "FK_CharacterRecruitments_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CharacterSubmissions",
                columns: table => new
                {
                    CharacterSubmissionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CharacterRecruitmentId = table.Column<int>(type: "int", nullable: false),
                    ProfileId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    CharacterName = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CharacterSubmissions", x => x.CharacterSubmissionId);
                    table.ForeignKey(
                        name: "FK_CharacterSubmissions_CharacterRecruitments_CharacterRecruitmentId",
                        column: x => x.CharacterRecruitmentId,
                        principalTable: "CharacterRecruitments",
                        principalColumn: "CharacterRecruitmentId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CharacterSubmissions_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "ProfileID");
                });

            migrationBuilder.CreateTable(
                name: "EpisodeCharacters",
                columns: table => new
                {
                    EpisodeCharacterId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EpisodeId = table.Column<int>(type: "int", nullable: false),
                    CharacterSubmissionId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpisodeCharacters", x => x.EpisodeCharacterId);
                    table.ForeignKey(
                        name: "FK_EpisodeCharacters_CharacterSubmissions_CharacterSubmissionId",
                        column: x => x.CharacterSubmissionId,
                        principalTable: "CharacterSubmissions",
                        principalColumn: "CharacterSubmissionId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EpisodeCharacters_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "EpisodeID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CharacterRecruitments_NovelId",
                table: "CharacterRecruitments",
                column: "NovelId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CharacterSubmissions_CharacterRecruitmentId_Status",
                table: "CharacterSubmissions",
                columns: new[] { "CharacterRecruitmentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CharacterSubmissions_ProfileId",
                table: "CharacterSubmissions",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCharacters_CharacterSubmissionId",
                table: "EpisodeCharacters",
                column: "CharacterSubmissionId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCharacters_EpisodeId_CharacterSubmissionId",
                table: "EpisodeCharacters",
                columns: new[] { "EpisodeId", "CharacterSubmissionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EpisodeCharacters");

            migrationBuilder.DropTable(
                name: "CharacterSubmissions");

            migrationBuilder.DropTable(
                name: "CharacterRecruitments");

            migrationBuilder.DropColumn(
                name: "CharacterCardFieldsJson",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "CharacterCardUpdatedAt",
                table: "Series");
        }
    }
}
