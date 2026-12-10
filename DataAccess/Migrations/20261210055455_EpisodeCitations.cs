using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class EpisodeCitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EpisodeCitations",
                columns: table => new
                {
                    EpisodeCitationId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EpisodeId = table.Column<int>(type: "int", nullable: false),
                    VotingId = table.Column<int>(type: "int", nullable: true),
                    NovelId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpisodeCitations", x => x.EpisodeCitationId);
                    table.CheckConstraint("CK_EpisodeCitations_VotingOrNovel", "([VotingId] IS NOT NULL AND [NovelId] IS NULL) OR ([VotingId] IS NULL AND [NovelId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_EpisodeCitations_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "EpisodeID");
                    table.ForeignKey(
                        name: "FK_EpisodeCitations_Novels_NovelId",
                        column: x => x.NovelId,
                        principalTable: "Novels",
                        principalColumn: "NovelID");
                    table.ForeignKey(
                        name: "FK_EpisodeCitations_Votings_VotingId",
                        column: x => x.VotingId,
                        principalTable: "Votings",
                        principalColumn: "VotingID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCitations_EpisodeId_NovelId",
                table: "EpisodeCitations",
                columns: new[] { "EpisodeId", "NovelId" },
                unique: true,
                filter: "[NovelId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCitations_EpisodeId_VotingId",
                table: "EpisodeCitations",
                columns: new[] { "EpisodeId", "VotingId" },
                unique: true,
                filter: "[VotingId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCitations_NovelId",
                table: "EpisodeCitations",
                column: "NovelId");

            migrationBuilder.CreateIndex(
                name: "IX_EpisodeCitations_VotingId",
                table: "EpisodeCitations",
                column: "VotingId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EpisodeCitations");
        }
    }
}
