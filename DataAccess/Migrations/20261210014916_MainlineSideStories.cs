using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class MainlineSideStories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AnchorEpisodeID",
                table: "Novels",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AnchorNote",
                table: "Novels",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SeriesRole",
                table: "Novels",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SideStoryStatus",
                table: "Novels",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_Novels_AnchorEpisodeID",
                table: "Novels",
                column: "AnchorEpisodeID",
                filter: "[AnchorEpisodeID] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Novels_Episodes_AnchorEpisodeID",
                table: "Novels",
                column: "AnchorEpisodeID",
                principalTable: "Episodes",
                principalColumn: "EpisodeID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Novels_Episodes_AnchorEpisodeID",
                table: "Novels");

            migrationBuilder.DropIndex(
                name: "IX_Novels_AnchorEpisodeID",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "AnchorEpisodeID",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "AnchorNote",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "SeriesRole",
                table: "Novels");

            migrationBuilder.DropColumn(
                name: "SideStoryStatus",
                table: "Novels");
        }
    }
}
